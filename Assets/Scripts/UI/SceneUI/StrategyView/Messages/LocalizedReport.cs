using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Messages;

/// <summary>
/// Projects live reports and previously saved text for this player.
/// </summary>
internal static class LocalizedReport
{
    /// <summary>
    /// Returns the subject to show in the report list.
    /// </summary>
    /// <param name="message">The delivered report.</param>
    /// <returns>The translated subject or its stored text.</returns>
    internal static string LocalizedTitle(this Message message) =>
        Resolve(message, message.TitleSource, message.Title);

    /// <summary>
    /// Returns the detailed report for the message or battle window.
    /// </summary>
    /// <param name="message">The delivered report.</param>
    /// <returns>The translated text or its stored body.</returns>
    internal static string LocalizedBody(this Message message) =>
        Resolve(message, message.BodySource, message.Body);

    /// <summary>
    /// Substitutes arguments without evaluating a translated value as a new template.
    /// </summary>
    /// <param name="report">The delivered sentence and its visible values.</param>
    /// <param name="translate">Looks up a sentence or a name for the current reader.</param>
    /// <returns>The requested wording, retaining the source if a placeholder is missing or unknown.</returns>
    internal static string Render(this ReportText report, Func<string, string> translate)
    {
        if (report.Sections != null)
            return string.Concat(report.Sections.Select(section => section.Render(translate)));

        string local = translate(report.Template);
        if (report.Arguments == null)
            return local.Contains('{') ? report.Text : local;

        var used = new HashSet<string>(StringComparer.Ordinal);
        bool valid = true;
        string rendered = ReportText.Token.Replace(
            local,
            match =>
            {
                string name = match.Groups["name"].Value;
                if (!report.Arguments.TryGetValue(name, out string value))
                {
                    valid = false;
                    return string.Empty;
                }
                used.Add(name);
                if (
                    report.Phrases != null
                    && report.Phrases.TryGetValue(name, out ReportText phrase)
                )
                    return phrase.Render(translate);
                return translate(value);
            }
        );
        return valid && used.Count == report.Arguments.Count ? rendered : report.Text;
    }

    /// <summary>
    /// Leaves chat untouched and only expands templates that still match the delivered text.
    /// </summary>
    /// <param name="message">The message containing the text.</param>
    /// <param name="source">The available template and arguments.</param>
    /// <param name="stored">The displayed text when no template is available.</param>
    /// <returns>The wording for this client.</returns>
    private static string Resolve(Message message, ReportText source, string stored)
    {
        if (!GameText.IsTranslated || message.Type == MessageType.Chat)
            return stored;
        return source != null && source.Text == stored
            ? source.Render(GameText.Label)
            : GameText.Label(stored);
    }
}
