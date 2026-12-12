using FluentAssertions;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

#pragma warning disable VSTHRD200 // async method names should end with "Async"

namespace YarnLanguageServer.Tests
{
    /// <summary>
    /// Tests for hover, definitions, references, rename and code lenses of
    /// nodes, node groups, enums and the actions of a definitions file.
    /// </summary>
    public class SymbolTests : LanguageServerTestsBase
    {
        private static readonly string WorkspacePath = Path.Combine(TestUtility.PathToTestData, "Symbols");
        private static readonly string MainFile = Path.Combine(WorkspacePath, "Symbols.yarn");
        private static readonly string OtherFile = Path.Combine(WorkspacePath, "Other.yarn");
        private static readonly string DefinitionsFile = Path.Combine(WorkspacePath, "Actions.ysls.json");

        public SymbolTests(ITestOutputHelper outputHelper) : base(outputHelper)
        {
        }

        protected override string RootPath => WorkspacePath;

        /// <summary>
        /// Gets a position inside a word on a line of a file.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="lineText">Text that the line starts with, after its
        /// indentation. The first such line is used.</param>
        /// <param name="word">The word in the line. The last occurrence is
        /// used.</param>
        private static Position PositionOf(string path, string lineText, string word)
        {
            var lines = File.ReadAllLines(path);
            var lineIndex = Array.FindIndex(lines, l => l.TrimStart().StartsWith(lineText, StringComparison.Ordinal));
            lineIndex.Should().BeGreaterThanOrEqualTo(0, $"the file should have a line that starts with '{lineText}'");
            var column = lines[lineIndex].LastIndexOf(word, StringComparison.Ordinal);
            column.Should().BeGreaterThanOrEqualTo(0, $"the line should contain '{word}'");
            return new Position(lineIndex, column + 1);
        }

        private static string TextAt(Location location)
        {
            var lines = File.ReadAllLines(location.Uri.GetFileSystemPath());
            location.Range.Start.Line.Should().Be(location.Range.End.Line);
            return lines[location.Range.Start.Line][location.Range.Start.Character..location.Range.End.Character];
        }

        private static string LineOf(Location location)
        {
            return File.ReadAllLines(location.Uri.GetFileSystemPath())[location.Range.Start.Line].Trim();
        }

        private static async Task<string?> GetHoverText(OmniSharp.Extensions.LanguageServer.Protocol.Client.ILanguageClient client, string path, string lineText, string word)
        {
            var hover = await client.RequestHover(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = path },
                Position = PositionOf(path, lineText, word),
            });

            return hover?.Contents.MarkupContent?.Value;
        }

        private static async Task<List<Location>> GetDefinitions(OmniSharp.Extensions.LanguageServer.Protocol.Client.ILanguageClient client, string path, string lineText, string word)
        {
            var definitions = await client.RequestDefinition(new DefinitionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = path },
                Position = PositionOf(path, lineText, word),
            });

            return definitions.Select(d => d.Location!).ToList();
        }

        private static async Task<List<Location>> GetReferences(OmniSharp.Extensions.LanguageServer.Protocol.Client.ILanguageClient client, string path, string lineText, string word)
        {
            var references = await client.RequestReferences(new ReferenceParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = path },
                Position = PositionOf(path, lineText, word),
                Context = new ReferenceContext { IncludeDeclaration = true },
            });

            return references?.ToList() ?? new List<Location>();
        }

        [Fact]
        public async Task Server_OnHoverJumpDestination_DescribesTheNode()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, "<<jump Shelter>>", "Shelter");

            text.Should().Contain("Node: `Shelter`");
            text.Should().Contain("Guide: It is dry in here.", "the hover should show the start of the node");
            text.Should().NotContain("File:", "the node is in the same file");
        }

        [Fact]
        public async Task Server_OnHoverNodeTitle_ShowsItsHeaders()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, "title: Start", "Start");

            text.Should().Contain("Node: `Start`");
            text.Should().Contain("`tags: intro town`");
        }

        [Fact]
        public async Task Server_OnHoverJumpToAnotherFile_NamesTheFile()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, "<<jump Elsewhere>>", "Elsewhere");

            text.Should().Contain("Node: `Elsewhere`");
            text.Should().Contain("File: `Other.yarn`");
        }

        [Fact]
        public async Task Server_OnHoverDetourToNodeGroup_ListsItsNodes()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, "<<detour Market>>", "Market");

            text.Should().Contain("Node group: `Market` (2 nodes)");
            text.Should().Contain("`when: $weather == Weather.Sun`");
            text.Should().Contain("`when: always`");
        }

        [Fact]
        public async Task Server_OnHoverJumpToMissingNode_GivesNothing()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var path = Path.Combine(TestUtility.PathToTestWorkspace, "Project1", "Test.yarn");

            // 'Jump2Test' is not the title of any node.
            var hover = await client.RequestHover(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = path },
                Position = PositionOf(path, "<<jump Jump2Test>>", "Jump2Test"),
            });

            hover.Should().BeNull();
        }

        [Theory]
        [InlineData("<<enum Weather>>", "Weather")]
        [InlineData("<<declare $weather", "Weather")] // the type after 'as'
        [InlineData("<<if $weather == Weather.Rain>>", "Weather")]
        [InlineData("when: $weather == Weather.Sun", "Weather")]
        public async Task Server_OnHoverEnum_ListsItsCases(string lineText, string word)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, lineText, word);

            text.Should().Contain("Enum: `Weather`");
            text.Should().Contain("- `Rain` = `0`");
            text.Should().Contain("- `Sun` = `1`");
            text.Should().NotContain("Calm", "that case belongs to another enum");
        }

        [Theory]
        [InlineData("<<case Sun>>", "Sun", "Enum case: `Weather.Sun`", "Value: `1`")]
        [InlineData("<<declare $weather", "Sun", "Enum case: `Weather.Sun`", "Value: `1`")]
        [InlineData("<<set $weather = .Sun>>", "Sun", "Enum case: `Weather.Sun`", "Value: `1`")] // no enum name; one enum has this case
        [InlineData("<<if $weather == Weather.Rain>>", "Rain", "Enum case: `Weather.Rain`", "Value: `0`")]
        [InlineData("<<case Rain = \"sad\">>", "Rain", "Enum case: `Mood.Rain`", "Value: `\"sad\"`")]
        [InlineData("<<declare $mood", "Calm", "Enum case: `Mood.Calm`", "Value: `\"calm\"`")]
        public async Task Server_OnHoverEnumCase_ShowsItsEnumAndValue(string lineText, string word, string expectedName, string expectedValue)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var text = await GetHoverText(client, MainFile, lineText, word);

            text.Should().Contain(expectedName);
            text.Should().Contain(expectedValue);
        }

        [Fact]
        public async Task Server_OnHoverEnumWithDocumentationComments_ShowsTheComments()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var enumText = await GetHoverText(client, MainFile, "<<declare $weather", "Weather");
            var caseText = await GetHoverText(client, MainFile, "<<if $weather == Weather.Rain>>", "Rain");

            enumText.Should().Contain("The weather of the day.");
            caseText.Should().Contain("Water falls from the sky.");
        }

        [Theory]
        [InlineData("<<set $mood = .Rain>>", "Rain")] // two enums have a case of this name
        [InlineData("<<declare $total = 0>>", "0")]
        [InlineData("Guide: It is dry in here.", "dry")]
        public async Task Server_OnHoverSomethingElse_GivesNothing(string lineText, string word)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var hover = await client.RequestHover(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
                Position = PositionOf(MainFile, lineText, word),
            });

            hover.Should().BeNull();
        }

        [Theory]
        [InlineData("<<declare $weather", "Weather")]
        [InlineData("<<if $weather == Weather.Rain>>", "Weather")]
        [InlineData("<<enum Weather>>", "Weather")]
        public async Task Server_OnDefinitionOfEnum_GoesToItsDeclaration(string lineText, string word)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, MainFile, lineText, word);

            var definition = definitions.Should().ContainSingle().Subject;
            LineOf(definition).Should().Be("<<enum Weather>>");
            TextAt(definition).Should().Be("Weather");
        }

        [Theory]
        [InlineData("<<if $weather == Weather.Rain>>", "Rain", "<<case Rain>>")]
        [InlineData("<<set $weather = .Sun>>", "Sun", "<<case Sun>>")]
        [InlineData("<<declare $mood", "Calm", "<<case Calm = \"calm\">>")]
        public async Task Server_OnDefinitionOfEnumCase_GoesToItsCaseStatement(string lineText, string word, string expectedLine)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, MainFile, lineText, word);

            var definition = definitions.Should().ContainSingle().Subject;
            LineOf(definition).Should().Be(expectedLine);
            TextAt(definition).Should().Be(word);
        }

        [Fact]
        public async Task Server_OnDefinitionOfEnumFromAnotherFile_GoesToItsDeclaration()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, OtherFile, "<<set $weather = Weather.Rain>>", "Rain");

            var definition = definitions.Should().ContainSingle().Subject;
            definition.Uri.GetFileSystemPath().Should().Be(MainFile);
            LineOf(definition).Should().Be("<<case Rain>>");
        }

        [Fact]
        public async Task Server_OnDefinitionOfNodeGroup_GoesToEachOfItsNodes()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, MainFile, "<<detour Market>>", "Market");

            definitions.Should().HaveCount(2);
            definitions.Should().AllSatisfy(d => LineOf(d).Should().Be("title: Market"));
            definitions.Select(d => d.Range.Start.Line).Should().OnlyHaveUniqueItems();
        }

        [Theory]
        [InlineData("<<custom_command \"wave\">>", "custom_command", 3)]
        [InlineData("<<set $total = custom_function(2)>>", "custom_function", 22)]
        [InlineData("<<shared_name>>", "shared_name", 13)] // the command of this name
        [InlineData("<<set $total = shared_name()>>", "shared_name", 18)] // the function of this name
        public async Task Server_OnDefinitionOfActionFromDefinitionsFile_GoesToItsEntry(string lineText, string word, int expectedLine)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, MainFile, lineText, word);

            var definition = definitions.Should().ContainSingle().Subject;
            definition.Uri.GetFileSystemPath().Should().Be(DefinitionsFile);
            definition.Range.Start.Line.Should().Be(expectedLine);
            TextAt(definition).Should().Be(word);
        }

        [Fact]
        public async Task Server_OnDefinitionOfBuiltInFunction_GivesNothing()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var definitions = await GetDefinitions(client, MainFile, "<<set $seen = visited", "visited");

            definitions.Should().BeEmpty("built-in functions are not defined in a file of the workspace");
        }

        [Fact]
        public async Task Server_OnReferencesOfEnum_ReturnsDeclarationAndUses()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var references = await GetReferences(client, MainFile, "<<enum Weather>>", "Weather");

            references.Should().AllSatisfy(r => TextAt(r).Should().Be("Weather"));
            LineOf(references.First()).Should().Be("<<enum Weather>>", "the declaration comes first");
            references.Select(LineOf).Should().BeEquivalentTo(new[]
            {
                "<<enum Weather>>",
                "<<declare $weather = Weather.Sun as Weather>>",
                "<<declare $weather = Weather.Sun as Weather>>",
                "<<if $weather == Weather.Rain>>",
                "when: $weather == Weather.Sun",
                "<<set $weather = Weather.Rain>>",
            });
            references.Should().OnlyHaveUniqueItems();
        }

        [Theory]
        [InlineData("<<case Sun>>")]
        [InlineData("<<set $weather = .Sun>>")]
        public async Task Server_OnReferencesOfEnumCase_ReturnsDeclarationAndUses(string lineText)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var references = await GetReferences(client, MainFile, lineText, "Sun");

            references.Should().AllSatisfy(r => TextAt(r).Should().Be("Sun"));
            references.Select(LineOf).Should().BeEquivalentTo(new[]
            {
                "<<case Sun>>",
                "<<declare $weather = Weather.Sun as Weather>>",
                "<<set $weather = .Sun>>",
                "when: $weather == Weather.Sun",
            });
        }

        [Fact]
        public async Task Server_OnReferencesOfEnumCase_LeavesOutCasesOfOtherEnums()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            // 'Rain' is a case of Weather and of Mood.
            var references = await GetReferences(client, MainFile, "<<if $weather == Weather.Rain>>", "Rain");

            references.Select(LineOf).Should().BeEquivalentTo(new[]
            {
                "<<case Rain>>",
                "<<if $weather == Weather.Rain>>",
                "<<set $weather = Weather.Rain>>",
            });
        }

        [Fact]
        public async Task Server_OnRenameOfEnum_RenamesDeclarationAndUses()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var position = PositionOf(MainFile, "<<if $weather == Weather.Rain>>", "Weather");

            var prepared = await client.PrepareRename(new PrepareRenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
                Position = position,
            });

            prepared.Should().NotBeNull();
            prepared!.Range!.Start.Character.Should().Be(17);
            prepared!.Range!.End.Character.Should().Be(24);

            var edit = await client.RequestRename(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
                Position = position,
                NewName = "Sky",
            });

            edit.Should().NotBeNull();
            var changes = edit!.DocumentChanges!.Select(c => c.TextDocumentEdit!).ToList();
            changes.Should().HaveCount(2, "the enum is used in two files");
            changes.SelectMany(c => c.Edits).Should().HaveCount(6);
            changes.SelectMany(c => c.Edits).Should().AllSatisfy(e => e.NewText.Should().Be("Sky"));
            changes.SelectMany(c => c.Edits.Select(e => (c.TextDocument.Uri, e.Range))).Should().OnlyHaveUniqueItems();
        }

        [Fact]
        public async Task Server_OnRenameOfEnumCase_RenamesCaseStatementAndUses()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var edit = await client.RequestRename(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
                Position = PositionOf(MainFile, "<<case Sun>>", "Sun"),
                NewName = "Clear",
            });

            edit.Should().NotBeNull();
            var change = edit!.DocumentChanges!.Should().ContainSingle().Subject.TextDocumentEdit!;
            change.Edits.Should().HaveCount(4);
        }

        [Theory]
        [InlineData("9lives")]
        [InlineData("Two Words")]
        [InlineData("$name")]
        [InlineData("a.b")]
        public async Task Server_OnRenameOfEnumToInvalidName_MakesNoEdit(string newName)
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var edit = await client.RequestRename(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
                Position = PositionOf(MainFile, "<<enum Weather>>", "Weather"),
                NewName = newName,
            });

            edit.Should().BeNull();
        }

        [Fact]
        public async Task Server_OnPrepareRenameOfBuiltInType_GivesNothing()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var path = Path.Combine(TestUtility.PathToTestWorkspace, "Project1", "Test.yarn");

            // A position in plain dialogue text.
            var prepared = await client.PrepareRename(new PrepareRenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = path },
                Position = PositionOf(path, "This is a line.", "line"),
            });

            prepared.Should().BeNull();
        }

        [Fact]
        public async Task Server_OnCodeLens_OffersReferencesWithTheEditorCommand()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var lenses = await client.RequestCodeLens(new CodeLensParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
            });

            lenses.Should().NotBeNull();
            lenses!.Select(l => l.Command!.Name).Should().NotContain(
                new[] { Commands.ShowReferences, Commands.ShowNodeInGraphView },
                "only the extension for Visual Studio Code has these commands");

            var shelterLine = PositionOf(MainFile, "title: Shelter", "Shelter").Line;
            var lens = lenses!.Should().ContainSingle(l => l.Range.Start.Line == shelterLine).Subject;

            lens.Command!.Title.Should().Be("1 reference");
            lens.Command.Name.Should().Be("editor.action.showReferences");

            // The arguments are a document URI, a position and a list of
            // locations, in the form that the protocol uses.
            var arguments = lens.Command.Arguments!;
            arguments.Should().HaveCount(3);
            arguments[0].ToString().Should().Be(OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(MainFile).ToString());
            ((int)arguments[1]["line"]!).Should().Be(shelterLine);

            var locations = arguments[2].Should().BeOfType<Newtonsoft.Json.Linq.JArray>().Subject;
            var location = locations.Should().ContainSingle().Subject;
            location["uri"]!.ToString().Should().Be(arguments[0].ToString());
            var jumpPosition = PositionOf(MainFile, "<<jump Shelter>>", "Shelter");
            ((int)location["range"]!["start"]!["line"]!).Should().Be(jumpPosition.Line);
            ((int)location["range"]!["start"]!["character"]!).Should().Be(jumpPosition.Character - 1);
            ((int)location["range"]!["end"]!["character"]!).Should().Be(jumpPosition.Character - 1 + "Shelter".Length);
        }

        [Fact]
        public async Task Server_OnCodeLensForNodeGroup_CountsJumpsAndNotTheOtherTitles()
        {
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);

            var lenses = await client.RequestCodeLens(new CodeLensParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
            });

            var lines = File.ReadAllLines(MainFile);
            var marketLenses = lenses!.Where(l => lines[l.Range.Start.Line] == "title: Market").ToList();

            // Each of the two nodes has a lens for its references and a lens
            // for its complexity.
            marketLenses.Where(l => l.Command!.Name == "editor.action.showReferences")
                .Should().HaveCount(2)
                .And.AllSatisfy(l => l.Command!.Title.Should().Be("2 references", "one detour and one jump go to this node group"));
            marketLenses.Where(l => l.Command!.Title.StartsWith("Complexity: ")).Should().HaveCount(2);

            var startLens = lenses!.Should().ContainSingle(l => l.Range.Start.Line == 0).Subject;
            startLens.Command!.Title.Should().Be("0 references");
        }

        [Theory]
        [InlineData("Visual Studio Code")]
        [InlineData("Visual Studio Code - Insiders")]
        [InlineData("VSCodium")]
        public async Task Server_OnCodeLensForVisualStudioCode_OffersTheCommandsOfItsExtension(string clientName)
        {
            var (client, server) = await Initialize(
                options =>
                {
                    ConfigureClient(options);
                    options.ClientInfo = new ClientInfo { Name = clientName };
                },
                ConfigureServer);

            var lenses = await client.RequestCodeLens(new CodeLensParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = MainFile },
            });

            var shelterLine = PositionOf(MainFile, "title: Shelter", "Shelter").Line;
            var shelterLenses = lenses!.Where(l => l.Range.Start.Line == shelterLine).ToList();

            shelterLenses.Select(l => l.Command!.Name).Should().BeEquivalentTo(new[]
            {
                Commands.ShowReferences,
                Commands.ShowNodeInGraphView,
            });
            shelterLenses.Single(l => l.Command!.Name == Commands.ShowReferences).Command!.Title.Should().Be("1 reference");
        }
    }
}
