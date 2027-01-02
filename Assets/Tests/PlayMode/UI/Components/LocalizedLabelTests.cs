using System;
using System.IO;
using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public sealed class LocalizedLabelTests
    {
        private GameObject _root;
        private string _path;
        private TMP_Text _label;

        /// <summary>
        /// Creates a disabled control with the same authored caption as a generated prefab.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string directory = Directory
                .CreateDirectory(Path.Combine(_path, "Localization"))
                .FullName;
            File.WriteAllText(
                Path.Combine(directory, "pl.xml"),
                "<Localization Language=\"pl\"><String Key=\"OPTIONS\">OPCJE</String></Localization>"
            );
            GameText.Load(_path, "test", "en");
            _root = new GameObject("Caption", typeof(RectTransform));
            _root.SetActive(false);
            _label = _root.AddComponent<TextMeshProUGUI>();
            _label.text = "OPTIONS";
            _root.AddComponent<LocalizedLabel>().Bind(_label);
        }

        /// <summary>
        /// Removes the temporary control and language file.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _root.SetActive(false);
            UnityEngine.Object.Destroy(_root);
            GameText.Clear();
            Directory.Delete(_path, true);
        }

        [Test]
        public void Bind_VisibleControl_UpdatesWhenLanguageChanges()
        {
            _root.SetActive(true);
            GameText.Select("pl");
            Assert.That(_label.text, Is.EqualTo("OPCJE"));
            GameText.Select("en");
            Assert.That(_label.text, Is.EqualTo("OPTIONS"));
        }

        [Test]
        public void Bind_HiddenControl_UsesCurrentLanguageWhenOpened()
        {
            GameText.Select("pl");
            _root.SetActive(true);
            Assert.That(_label.text, Is.EqualTo("OPCJE"));
        }

        [Test]
        public void Bind_PackReloadedWithSameLanguage_RefreshesVisibleText()
        {
            _root.SetActive(true);
            GameText.Select("pl");
            File.WriteAllText(
                Path.Combine(_path, "Localization", "pl.xml"),
                "<Localization Language=\"pl\"><String Key=\"OPTIONS\">USTAWIENIA</String></Localization>"
            );
            GameText.Load(_path, "other", "pl");
            Assert.That(_label.text, Is.EqualTo("USTAWIENIA"));
        }

        [Test]
        public void Bind_DynamicControl_PreservesRuntimeValue()
        {
            _root.SetActive(true);
            _label.text = "My save";
            GameText.Select("pl");
            Assert.That(_label.text, Is.EqualTo("My save"));
        }
    }
}
