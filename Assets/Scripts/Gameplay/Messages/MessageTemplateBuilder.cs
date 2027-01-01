using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Messages;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves configured templates into message content and delivery metadata.
    /// </summary>
    internal sealed class MessageTemplateBuilder
    {
        /// <summary>
        /// Resolves a message definition and template values into prepared message content.
        /// </summary>
        /// <param name="definition">The message definition to build from.</param>
        /// <param name="faction">The faction receiving the message.</param>
        /// <param name="values">The template values to apply.</param>
        /// <param name="imageFaction">The faction used to resolve faction-specific image paths.</param>
        /// <param name="imageOverride">The image path to use instead of the definition image path.</param>
        /// <param name="overlayImagePath">The overlay image path to assign to the message.</param>
        /// <param name="officerVoicePath">The officer voice path to assign to the message.</param>
        /// <param name="subjectTemplate">The optional subject template override.</param>
        /// <param name="bodyTemplate">The optional body template override.</param>
        /// <param name="phrases">Independently translated phrases embedded in the message.</param>
        /// <param name="messageType">The category selected for this report, if specified.</param>
        /// <returns>The prepared delivery, or null when no definition was provided.</returns>
        public MessageDelivery Build(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            Faction imageFaction = null,
            string imageOverride = null,
            string overlayImagePath = null,
            string officerVoicePath = null,
            string subjectTemplate = null,
            string bodyTemplate = null,
            MessageType? messageType = null,
            IReadOnlyDictionary<string, ReportText> phrases = null
        )
        {
            if (definition == null)
                return null;

            MessageBackgroundImage background = definition.BackgroundImage;
            if (background != null)
            {
                int sourceCount =
                    (string.IsNullOrWhiteSpace(background.Key) ? 0 : 1)
                    + (string.IsNullOrWhiteSpace(background.Path) ? 0 : 1)
                    + (string.IsNullOrWhiteSpace(background.Binding) ? 0 : 1);
                if (sourceCount != 1 || !string.IsNullOrWhiteSpace(background.Binding))
                    throw new InvalidOperationException(
                        "A message definition background requires exactly one Key or Path."
                    );
            }

            var title = new ReportText(subjectTemplate ?? definition.Subject, values, phrases);
            ReportText body =
                bodyTemplate == null && definition.SelectedBodySections != null
                    ? ReportText.Join(
                        definition.SelectedBodySections.Select(section => new ReportText(
                            section,
                            values
                        ))
                    )
                    : new ReportText(bodyTemplate ?? definition.Body, values, phrases);

            return new MessageDelivery
            {
                Recipient = faction,
                Message = new StatusMessage(
                    messageType ?? definition.MessageType,
                    title.Text,
                    body.Text
                )
                {
                    TitleSource = title,
                    BodySource = body,
                    ResultType = definition.ResultType,
                    BackgroundImageKey = definition.BackgroundImage?.Key,
                    DisplayImagePath =
                        imageOverride
                        ?? definition.GetDefaultImagePath((imageFaction ?? faction)?.InstanceID),
                    OverlayImagePath = definition.OverlayImage?.Path ?? overlayImagePath,
                    BackgroundAudioPath = GetAssetPath(
                        definition.BackgroundAudioPath,
                        definition.BackgroundAudioPaths,
                        faction?.InstanceID
                    ),
                    OfficerVoicePath = officerVoicePath ?? definition.OfficerVoicePath,
                },
            };
        }

        /// <summary>
        /// Gets the configured asset path for a key.
        /// </summary>
        /// <param name="defaultPath">The fallback asset path.</param>
        /// <param name="keyedPaths">The keyed asset paths.</param>
        /// <param name="key">The key to resolve.</param>
        /// <returns>The keyed asset path when present; otherwise the fallback asset path.</returns>
        private static string GetAssetPath(
            string defaultPath,
            Dictionary<string, string> keyedPaths,
            string key
        )
        {
            if (
                !string.IsNullOrEmpty(key)
                && keyedPaths != null
                && keyedPaths.TryGetValue(key, out string path)
                && !string.IsNullOrEmpty(path)
            )
                return path;

            return defaultPath;
        }
    }
}
