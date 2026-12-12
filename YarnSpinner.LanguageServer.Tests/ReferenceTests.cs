using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using YarnLanguageServer.Handlers;

#pragma warning disable VSTHRD200 // async method names should end with "Async"

namespace YarnLanguageServer.Tests
{
    public class ReferenceTests(ITestOutputHelper outputHelper) : LanguageServerTestsBase(outputHelper)
    {
        [Fact]
        public async Task Workspace_FindsReferencesToNodes()
        {
            // Given
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var filePath = Path.Combine(TestUtility.PathToTestWorkspace, "JumpsAndDetours", "JumpsAndDetours.yarn");

            // When
            var workspace = server.GetRequiredService<Workspace>();
            var project = workspace.Projects.Single(p => p.Uri?.Path.EndsWith("JumpsAndDetours.yarnproject") ?? false);

            // Node1 jumps to Node2
            // Node2 detours to Node3
            // Node4 jumps to Node1 and Node2

            // Then

            (IEnumerable<Location> References, IEnumerable<NodeJump> Jumps) GetReferencesAndJumps(string name)
            {
                IEnumerable<Location> references = ReferencesHandler.GetReferences(project, name, YarnSymbolType.Node);
                IEnumerable<NodeJump> jumps = project.Nodes.Single(n => n.UniqueTitle == name).Jumps;
                return (references, jumps);
            }

            var node1 = GetReferencesAndJumps("Node1");
            var node2 = GetReferencesAndJumps("Node2");
            var node3 = GetReferencesAndJumps("Node3");
            var node4 = GetReferencesAndJumps("Node4");

            using (new FluentAssertions.Execution.AssertionScope())
            {

                node1.References.Should().HaveCount(2);
                node1.Jumps.Should().HaveCount(2);
                node1.Jumps.Should().Contain(j => j.DestinationTitle == "Node2" && j.Type == NodeJump.JumpType.Jump);

                node2.References.Should().HaveCount(3);
                node2.Jumps.Should().HaveCount(1);
                node2.Jumps.Should().Contain(j => j.DestinationTitle == "Node3" && j.Type == NodeJump.JumpType.Detour);

                node3.References.Should().HaveCount(2);
                node3.Jumps.Should().HaveCount(0);

                node4.References.Should().HaveCount(1);
                node4.Jumps.Should().HaveCount(2);
                node4.Jumps.Should().Contain(j => j.DestinationTitle == "Node1" && j.Type == NodeJump.JumpType.Jump);
                node4.Jumps.Should().Contain(j => j.DestinationTitle == "Node2" && j.Type == NodeJump.JumpType.Jump);
            }
        }

        private static Position GetPositionInLine(string filePath, string line, string text)
        {
            var lineIndex = File.ReadAllLines(filePath).Index().First(l => l.Item == line).Index;
            return new Position(lineIndex, line.IndexOf(text) + 1);
        }

        [Fact]
        public async Task Server_OnReferencesRequestedAtNodeTitle_ReturnsTitleAndJumps()
        {
            // Given
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var filePath = Path.Combine(TestUtility.PathToTestWorkspace, "JumpsAndDetours", "JumpsAndDetours.yarn");

            // When
            var references = await client.RequestReferences(new ReferenceParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = filePath },
                Position = GetPositionInLine(filePath, "title: Node2", "Node2"),
                Context = new ReferenceContext { IncludeDeclaration = true },
            });

            // Then
            references.Should().HaveCount(3, "Node2 has a title and two jumps to it");
        }

        [Fact]
        public async Task Server_OnRenameRequestedAtNodeTitle_RenamesTitleAndJumps()
        {
            // Given
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var filePath = Path.Combine(TestUtility.PathToTestWorkspace, "JumpsAndDetours", "JumpsAndDetours.yarn");
            var position = GetPositionInLine(filePath, "title: Node2", "Node2");

            // When
            var range = await client.PrepareRename(new PrepareRenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = filePath },
                Position = position,
            });
            var edit = await client.RequestRename(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = filePath },
                Position = position,
                NewName = "Renamed",
            });

            // Then
            range.Should().NotBeNull("a node title can be renamed");
            range!.Range!.Start.Should().BeEquivalentTo(new Position(position.Line, "title: ".Length));
            range.Range.End.Should().BeEquivalentTo(new Position(position.Line, "title: Node2".Length));

            var edits = edit!.DocumentChanges!.SelectMany(change => change.TextDocumentEdit!.Edits).ToList();
            edits.Should().HaveCount(3);
            edits.Should().AllSatisfy(e => e.NewText.Should().Be("Renamed"));
        }

        [Fact]
        public async Task Server_OnReferencesRequestedAtVariable_ReturnsEachReferenceOnce()
        {
            // Given
            var (client, server) = await Initialize(ConfigureClient, ConfigureServer);
            var filePath = Path.Combine(TestUtility.PathToTestWorkspace, "Project1", "Test.yarn");
            var workspace = server.Workspace.GetService<Workspace>()!;
            var project = workspace.Projects.Single(p => p.Nodes.Any(n => n.SourceTitle == "CodeCompletionTests"));
            var insertionLine = project.Nodes.Single(n => n.SourceTitle == "CodeCompletionTests").BodyStartLine;

            ChangeTextInDocument(client, filePath, new Position(insertionLine, 0), "<<declare $reference_test = 1>>\n<<set $reference_test = $reference_test + 1>>\n");

            // When
            var references = await client.RequestReferences(new ReferenceParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = filePath },
                Position = new Position(insertionLine, "<<declare $ref".Length),
                Context = new ReferenceContext { IncludeDeclaration = true },
            });
            var edit = await client.RequestRename(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = filePath },
                Position = new Position(insertionLine, "<<declare $ref".Length),
                NewName = "$renamed",
            });

            // Then
            references.Should().HaveCount(3, "the variable is declared once and used twice");
            references.Select(r => r.Range).Should().OnlyHaveUniqueItems();

            var edits = edit!.DocumentChanges!.SelectMany(change => change.TextDocumentEdit!.Edits).ToList();
            edits.Should().HaveCount(3);
            edits.Select(e => e.Range).Should().OnlyHaveUniqueItems("two edits of the same range would write the new name twice");
        }
    }
}
