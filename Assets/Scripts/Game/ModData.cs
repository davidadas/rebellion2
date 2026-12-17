using System;
using System.Collections.Generic;
using System.Xml;
using Rebellion.SceneGraph;

namespace Rebellion.Game
{
    /// <summary>
    /// Reads and writes one mod's string values on a campaign or scene node.
    /// Values belong to the supplied object, including when copies share its instance ID.
    /// </summary>
    public sealed class ModData
    {
        private readonly string _prefix;

        /// <summary>
        /// Reserves a distinct key prefix even when a manifest ID contains a slash.
        /// </summary>
        /// <param name="modID">The stable identifier from the gameplay mod manifest.</param>
        internal ModData(string modID)
        {
            if (string.IsNullOrWhiteSpace(modID))
                throw new ArgumentException("A mod ID is required.", nameof(modID));
            _prefix = Uri.EscapeDataString(modID) + "/";
        }

        /// <summary>
        /// Adds or replaces a value, rejecting invalid XML before it can break a later save.
        /// </summary>
        /// <param name="owner">The campaign or scene node to update.</param>
        /// <param name="key">A case-sensitive name local to this mod.</param>
        /// <param name="value">The text to persist, including an empty string.</param>
        public void Set(IModDataOwner owner, string key, string value)
        {
            string name = GetName(owner, key);
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            XmlConvert.VerifyXmlChars(value);
            owner.ModData ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
            owner.ModData[name] = value;
        }

        /// <summary>
        /// Looks up a value without allocating storage on the owner.
        /// </summary>
        /// <param name="owner">The campaign or scene node to read.</param>
        /// <param name="key">A case-sensitive name local to this mod.</param>
        /// <param name="value">The stored text, or null if the key is absent.</param>
        /// <returns>Whether the key exists.</returns>
        public bool TryGet(IModDataOwner owner, string key, out string value)
        {
            string name = GetName(owner, key);
            value = null;
            return owner.ModData?.TryGetValue(name, out value) == true;
        }

        /// <summary>
        /// Removes a value and releases empty storage so it is omitted from saves.
        /// </summary>
        /// <param name="owner">The campaign or scene node to update.</param>
        /// <param name="key">A case-sensitive name local to this mod.</param>
        /// <returns>Whether the key was present.</returns>
        public bool Remove(IModDataOwner owner, string key)
        {
            string name = GetName(owner, key);
            if (owner.ModData?.Remove(name) != true)
                return false;
            if (owner.ModData.Count == 0)
                owner.ModData = null;
            return true;
        }

        /// <summary>
        /// Validates the target and qualifies a key for this mod's portion of the save.
        /// </summary>
        /// <param name="owner">The campaign or scene node being accessed.</param>
        /// <param name="key">The mod-local key.</param>
        /// <returns>The persistent key.</returns>
        private string GetName(IModDataOwner owner, string key)
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("A mod data key is required.", nameof(key));
            return _prefix + XmlConvert.VerifyXmlChars(key);
        }
    }
}
