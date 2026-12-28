using System;
using System.Linq;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace Rebellion.Analyzers.Tests
{
    [TestFixture]
    public sealed class DiagnosticAnalyzerTests
    {
        [Test]
        public void SupportedDiagnostics_AllRepositoryAnalyzers_HaveUniqueIds()
        {
            var ids = typeof(GameplayPartialTypeAnalyzer)
                .Assembly.GetExportedTypes()
                .Where(type =>
                    !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type)
                )
                .Select(type => (DiagnosticAnalyzer)Activator.CreateInstance(type))
                .SelectMany(analyzer => analyzer.SupportedDiagnostics)
                .Select(descriptor => descriptor.Id)
                .ToArray();

            Assert.That(ids, Is.Not.Empty);
            Assert.That(ids, Is.Unique);
        }
    }
}
