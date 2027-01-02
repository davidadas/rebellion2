using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rebellion.Game.Messages
{
    /// <summary>
    /// Keeps the text of a live report independent of the reader's language. Only arguments
    /// actually printed by the authored template are available to a translation.
    /// </summary>
    internal sealed class ReportText
    {
        internal static readonly Regex Token = new Regex(
            "\\{(?<name>[^{}]+)\\}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant
        );

        internal string Template { get; }
        internal IReadOnlyDictionary<string, string> Arguments { get; }
        internal IReadOnlyList<ReportText> Sections { get; }
        internal IReadOnlyDictionary<string, ReportText> Phrases { get; }

        internal string Text { get; }

        /// <summary>
        /// Captures an authored sentence and its visible substitution values at delivery time.
        /// </summary>
        /// <param name="template">The unexpanded sentence.</param>
        /// <param name="values">The values available to the author.</param>
        /// <param name="phrases">Arguments composed of other authored sentences.</param>
        internal ReportText(
            string template,
            Dictionary<string, string> values = null,
            IReadOnlyDictionary<string, ReportText> phrases = null
        )
        {
            Template = template ?? string.Empty;
            Phrases = phrases;
            if (!Template.Contains('{'))
            {
                Text = Template;
                return;
            }

            var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
            Arguments = arguments;
            Text = Token.Replace(
                Template,
                match =>
                {
                    string name = match.Groups["name"].Value;
                    if (values == null || !values.TryGetValue(name, out string value))
                        throw new InvalidOperationException(
                            $"Message template references unknown value '{name}'."
                        );
                    return arguments[name] = value ?? string.Empty;
                }
            );
        }

        /// <summary>
        /// Preserves the order of conditional sections already chosen by the event.
        /// </summary>
        /// <param name="sections">The selected report sections.</param>
        private ReportText(ReportText[] sections)
        {
            Sections = sections;
            Text = string.Concat(sections.Select(section => section.Text));
        }

        /// <summary>
        /// Combines independently translatable sections into a report.
        /// </summary>
        /// <param name="sections">The ordered body parts.</param>
        /// <returns>The complete text and its authored components.</returns>
        internal static ReportText Join(IEnumerable<ReportText> sections) =>
            new(sections.ToArray());
    }
}
