using System;
using Rebellion.Game.Messages;
using Rebellion.Game.Scripting;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Validates authored message-media sources and resolves paths supplied by event bindings.
    /// </summary>
    internal static class MessageMediaResolver
    {
        /// <summary>
        /// Resolves one background-image source to its external content path.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved value.</returns>
        internal static string Resolve(MessageBackgroundImage image, GameActionContext context)
        {
            if (image == null)
                return null;
            ValidateSource(image);
            if (!string.IsNullOrWhiteSpace(image.Key))
                return null;
            return ResolvePath(image.Path, image.Binding, context);
        }

        /// <summary>
        /// Resolves one background-audio source to its external content path.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved value.</returns>
        internal static string Resolve(MessageAudio audio, GameActionContext context)
        {
            if (audio == null)
                return null;
            ValidateSource(audio);
            return ResolvePath(audio.Path, audio.Binding, context);
        }

        /// <summary>
        /// Validates the media choices before the event is saved or installed.
        /// </summary>
        /// <param name="message">The message and its optional media settings.</param>
        internal static void ValidateSources(SendMessageAction message)
        {
            if (message.BackgroundImage != null)
                ValidateSource(message.BackgroundImage);
            if (message.BackgroundAudio != null)
                ValidateSource(message.BackgroundAudio);
            message.OfficerVoice?.ValidateSource();
        }

        /// <summary>
        /// Requires one configured source for a background image.
        /// </summary>
        /// <param name="image">The configured background image.</param>
        private static void ValidateSource(MessageBackgroundImage image)
        {
            int sourceCount =
                (string.IsNullOrWhiteSpace(image.Key) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(image.Path) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(image.Binding) ? 0 : 1);
            if (sourceCount != 1)
                throw new InvalidOperationException(
                    "BackgroundImage requires exactly one of Key, Path, or Binding."
                );
        }

        /// <summary>
        /// Requires one configured source for background audio.
        /// </summary>
        /// <param name="audio">The configured background audio.</param>
        private static void ValidateSource(MessageAudio audio)
        {
            int sourceCount =
                (string.IsNullOrWhiteSpace(audio.Path) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(audio.Binding) ? 0 : 1);
            if (sourceCount != 1)
                throw new InvalidOperationException(
                    "BackgroundAudio requires exactly one of Path or Binding."
                );
        }

        /// <summary>
        /// Resolves either an authored path or a path supplied by an event binding.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="binding">The binding.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved path.</returns>
        private static string ResolvePath(string path, string binding, GameActionContext context)
        {
            if (!string.IsNullOrWhiteSpace(path))
                return path;
            if (context.Evaluation?.TryGetBindingReference(binding, out string boundPath) == true)
                return boundPath;
            throw new InvalidOperationException(
                $"Message media could not resolve binding '{binding}'."
            );
        }
    }
}
