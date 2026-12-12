using FluentAssertions;
using System;
using System.Linq;
using Xunit;

namespace YarnLanguageServer.Tests
{
    public class DefinitionsFileTests
    {
        private static readonly Uri FileUri = new Uri("file:///project/Actions.ysls.json");

        private static string TextAt(string text, OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range)
        {
            var line = text.Split('\n')[range.Start.Line];
            return line[range.Start.Character..range.End.Character];
        }

        [Fact]
        public void DefinitionsFile_WithLocation_RecordsWhereEachActionIsWritten()
        {
            var text = string.Join("\n", new[]
            {
                "{",
                "  \"Commands\": [",
                "    { \"Documentation\": \"walk\", \"YarnName\": \"walk\" },",
                "    {",
                "      \"YarnName\": \"run\"",
                "    }",
                "  ],",
                "  \"Functions\": [ { \"YarnName\": \"walk\", \"ReturnType\": \"number\" } ]",
                "}",
            });

            var actions = new JsonConfigFile(text, false, FileUri).GetActions().ToList();

            actions.Should().HaveCount(3);
            actions.Should().AllSatisfy(a => a.SourceFileUri.Should().Be(FileUri));
            actions.Should().AllSatisfy(a => TextAt(text, a.SourceRange!).Should().Be(a.YarnName));

            var walkCommand = actions.Single(a => a.YarnName == "walk" && a.Type == ActionType.Command);
            walkCommand.SourceRange!.Start.Line.Should().Be(2);
            walkCommand.SourceRange.Start.Character.Should().Be(44, "the range is the name, not the documentation that has the same text");

            actions.Single(a => a.YarnName == "run").SourceRange!.Start.Line.Should().Be(4);
            actions.Single(a => a.YarnName == "walk" && a.Type == ActionType.Function).SourceRange!.Start.Line.Should().Be(7);
        }

        [Fact]
        public void DefinitionsFile_WithLowerCaseKeys_RecordsWhereEachActionIsWritten()
        {
            var text = "{ \"commands\": [ { \"yarnName\": \"walk\" } ] }";

            var action = new JsonConfigFile(text, false, FileUri).GetActions().Should().ContainSingle().Subject;

            action.SourceFileUri.Should().Be(FileUri);
            TextAt(text, action.SourceRange!).Should().Be("walk");
        }

        [Fact]
        public void DefinitionsFile_WithoutLocation_RecordsNoLocation()
        {
            var text = "{ \"Commands\": [ { \"YarnName\": \"walk\" } ] }";

            var action = new JsonConfigFile(text, true).GetActions().Should().ContainSingle().Subject;

            action.SourceFileUri.Should().BeNull();
            action.SourceRange.Should().BeNull();
        }

        [Fact]
        public void DefinitionsFile_WithActionThatNamesItsSource_KeepsThatSource()
        {
            var text = string.Join("\n", new[]
            {
                "{ \"Commands\": [ {",
                "  \"YarnName\": \"walk\",",
                "  \"DefinitionFile\": \"file:///project/Walk.cs\",",
                "  \"DefinitionRange\": { \"start\": { \"line\": 10, \"character\": 4 }, \"end\": { \"line\": 10, \"character\": 8 } }",
                "} ] }",
            });

            var action = new JsonConfigFile(text, false, FileUri).GetActions().Should().ContainSingle().Subject;

            action.SourceFileUri.Should().Be(new Uri("file:///project/Walk.cs"));
            action.SourceRange!.Start.Line.Should().Be(10);
        }
    }
}
