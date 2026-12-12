using FluentAssertions;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace YarnLanguageServer.Tests
{
    public class SemanticTokenTests
    {
        private const string Source = @"title: Start
tags: one two
---
// A comment on its own line
<<declare $gold = 1>>
<<my_command ""quoted text"" 2 three>> // A comment after a command
Mira: I have {$gold} coins. #line:abc123
-> Option one <<if $gold > 1>>
    Mira: Rich.
<<if $gold == 1 and visited(""Start"")>>
    <<set $gold = $gold + 1>>
<<endif>>
<<my_command {$gold} 4>>
{$gold}: A name that is an expression.
<<jump Start>>
===
";

        private record Token(int Line, int Character, int Length, string Type, string Text);

        private static List<Token> GetTokens(string source)
        {
            var legend = new SemanticTokensLegend
            {
                TokenTypes = new Container<SemanticTokenType>(SemanticTokenType.Defaults),
                TokenModifiers = new Container<SemanticTokenModifier>(SemanticTokenModifier.Defaults),
            };

            var yarnFile = new YarnFileData(source, new Uri("file:///Test.yarn"), null);

            var document = new SemanticTokensDocument(legend);
            var builder = document.Create();
            SemanticTokenVisitor.BuildSemanticTokens(builder, yarnFile);
            builder.Commit();

            var data = document.GetSemanticTokens().Data;
            var types = legend.TokenTypes.ToList();
            var lines = source.Split('\n');

            var tokens = new List<Token>();
            int line = 0;
            int character = 0;
            for (int i = 0; i < data.Length; i += 5)
            {
                line += data[i];
                character = data[i] == 0 ? character + data[i + 1] : data[i + 1];
                var length = data[i + 2];

                // A token that runs past the end of its line has no text here;
                // the tests below report it.
                var lineText = lines[line];
                var text = character + length <= lineText.Length ? lineText.Substring(character, length) : string.Empty;

                tokens.Add(new Token(line, character, length, types[data[i + 3]], text));
            }

            return tokens;
        }

        [Fact]
        public void SemanticTokens_StayOnTheirLine()
        {
            var lines = Source.Split('\n');

            var tokens = GetTokens(Source);

            tokens.Should().NotBeEmpty();
            tokens.Should().AllSatisfy(token =>
            {
                token.Length.Should().BeGreaterThan(0);
                (token.Character + token.Length).Should().BeLessThanOrEqualTo(lines[token.Line].Length, "a token should not include the line break");
            });
        }

        [Fact]
        public void SemanticTokens_DoNotOverlap()
        {
            var tokens = GetTokens(Source);

            for (int i = 1; i < tokens.Count; i++)
            {
                var previous = tokens[i - 1];
                var current = tokens[i];
                if (previous.Line == current.Line)
                {
                    current.Character.Should().BeGreaterThanOrEqualTo(previous.Character + previous.Length, $"'{current.Text}' should not overlap '{previous.Text}' on line {current.Line + 1}");
                }
            }
        }

        [Fact]
        public void SemanticTokens_ForComments_CoverTheComments()
        {
            var comments = GetTokens(Source).Where(t => t.Type == "comment").Select(t => t.Text);

            comments.Should().Equal(
                "// A comment on its own line",
                "// A comment after a command",
                "#line:abc123");
        }

        [Fact]
        public void SemanticTokens_ForCommandArguments_AreAtTheArguments()
        {
            var tokens = GetTokens(Source);

            tokens.Where(t => t.Type == "function").Select(t => t.Text).Should().Contain("my_command");
            tokens.Where(t => t.Type == "parameter").Select(t => t.Text).Should().Equal("\"quoted text\"", "2", "three", "4");
        }

        [Fact]
        public void SemanticTokens_ForVariables_AreReportedOnce()
        {
            var variables = GetTokens(Source).Where(t => t.Type == "variable").ToList();

            variables.Should().HaveCount(8);
            variables.Should().AllSatisfy(t => t.Text.Should().Be("$gold"));
            variables.Select(t => (t.Line, t.Character)).Should().OnlyHaveUniqueItems();
        }

        [Fact]
        public void SemanticTokens_ForNodeTitlesAndDestinations_AreClasses()
        {
            var classes = GetTokens(Source).Where(t => t.Type == "class").Select(t => (t.Line, t.Text));

            classes.Should().Equal((0, "Start"), (14, "Start"));
        }

        [Theory]
        [InlineData("play \"a b\" 0.8 \"c\\\"d\" x", new[] { 0, 5, 11, 15, 22 })]
        [InlineData("wave Clerk", new[] { 0, 5 })]
        [InlineData("  spaced   out  ", new[] { 2, 11 })]
        [InlineData("say \"one\" \"two\" three", new[] { 0, 4, 10, 16 })]
        public void CommandTextSplitter_ReportsWhereEachItemStarts(string commandText, int[] expectedOffsets)
        {
            var items = CommandTextSplitter.SplitCommandText(commandText, true);

            items.Select(i => i.Offset).Should().Equal(expectedOffsets);
        }
    }
}
