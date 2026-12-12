using FluentAssertions;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Yarn;

namespace YarnLanguageServer.Tests
{
    public class ActionDeclarationTests
    {
        private static string WorkspacePath = Path.Combine(TestUtility.PathToTestData, "ActionDeclarationTests");
        private static string ProjectPath = Path.Combine(WorkspacePath, "Test.yarnproject");

        [Fact]
        public void CSharpData_DocumentationCommentsAreExtracted()
        {
            var path = Path.Combine(TestUtility.PathToTestData, "TestWorkspace", "Project1", "ExampleCommands.cs");

            File.Exists(path).Should().BeTrue($"{path} should exist on disk");

            var uri = DocumentUri.FromFileSystemPath(path).ToUri();

            var source = File.ReadAllText(path);

            var data = CSharpFileData.ParseActionsFromCode(source, uri);

            var action = data.Should().ContainSingle(a => a.YarnName == "command_with_complex_documentation").Subject;

            action.Documentation.Should().Be("This command has <c>nested XML</c> nodes.");
        }

        [Fact]
        public async Task ActionDeclaration_AllYarnFunctions_AreCalled()
        {
            var workspace = new Workspace();
            workspace.Root = WorkspacePath;
            await workspace.InitializeAsync();

            var diagnostics = workspace.GetDiagnostics().SelectMany(d => d.Value);

            diagnostics.Should().NotContain(d => d.Severity == DiagnosticSeverity.Warning);
            diagnostics.Should().NotContain(d => d.Severity == DiagnosticSeverity.Error);

            var compiledOutput = await workspace.Projects.Single().CompileProjectAsync(false, Yarn.Compiler.CompilationJob.Type.FullCompilation, CancellationToken.None);
            var compiledProgram = compiledOutput.Program;

            compiledProgram.Should().NotBeNull();
            var declsNode = compiledProgram!.Nodes.Single(n => n.Key == "ActionDeclarations").Value;

            var functions = workspace.Projects.Single().Functions;

            foreach (var func in functions)
            {
                declsNode.Instructions.Should().Contain(i =>
                    i.InstructionTypeCase == Instruction.InstructionTypeOneofCase.CallFunc
                    && i.CallFunc.FunctionName == func.YarnName,
                    $"the node should call '{func.YarnName}()'"
                );
            }
        }

        [Fact]
        public async Task ActionDeclarations_AreAllPresentInLibrary()
        {
            var workspace = new Workspace();
            await workspace.InitializeAsync();

            var functions = workspace.Projects.Single().Functions;

            // Functions that the game engine provides, and that are not part of
            // the standard library.
            var functionsToOmit = new[] {
                "has_any_content",
            };

            foreach (var decl in functions)
            {
                if (functionsToOmit.Contains(decl.YarnName))
                {
                    continue;
                }

                StandardLibrary.TryGetFunction(decl.YarnName, out var functionType)
                    .Should().BeTrue($"{decl.YarnName} should be in the standard library");

                CheckFunctionTypeMatchesDeclaration(functionType, decl);
            }
        }

        [Fact]
        public async Task LibraryMethods_AreAllDeclared()
        {
            var workspace = new Workspace();
            await workspace.InitializeAsync();

            var functions = workspace.Projects.Single().Functions;

            var patternsToOmit = new[] {
                new Regex(@"^Number\."),
                new Regex(@"^String\."),
                new Regex(@"^Bool\."),
                new Regex(@"^Enum\."),
            };

            foreach (var libraryFunction in StandardLibrary.AllFunctions())
            {
                var name = libraryFunction.Key;
                var functionType = libraryFunction.Value;

                if (patternsToOmit.Any(pattern => pattern.IsMatch(name)))
                {
                    continue;
                }

                var decl = functions.Should().ContainSingle(f => f.YarnName == name).Subject;

                CheckFunctionTypeMatchesDeclaration(functionType, decl);
            }
        }

        private static void CheckFunctionTypeMatchesDeclaration(FunctionType functionType, Action decl)
        {
            functionType.ReturnType.Should().Be(decl.ReturnType, $"{decl.YarnName}'s return type is declared as {decl.ReturnType}");

            decl.Parameters.Should().HaveCount(functionType.Parameters.Count, $"{decl.YarnName} has {functionType.Parameters.Count} parameters in the standard library");

            for (int i = 0; i < functionType.Parameters.Count; i++)
            {
                functionType.Parameters[i].Should().Be(decl.Parameters[i].Type, $"parameter {i} of {decl.YarnName} is declared as {decl.Parameters[i].Type}");
            }
        }

        [Fact]
        public async Task ActionsFoundInCSharpFile_AreIdentified()
        {
            // Given
            var path = Path.Combine(TestUtility.PathToTestData, "TestWorkspace", "Project1", "ActionDeclarationUsage.yarn");

            var workspace = new Workspace();
            workspace.Root = Path.Combine(TestUtility.PathToTestData, "TestWorkspace", "Project1");
            workspace.Configuration.CSharpLookup = true;
            await workspace.InitializeAsync();

            // When
            var diagnostics = workspace
                .GetDiagnostics()
                .Where(d => d.Key.AbsolutePath.EndsWith("ActionDeclarationUsage.yarn"))
                .SelectMany(d => d.Value);

            // Then

            diagnostics.Should().NotContain(d => d.Severity == DiagnosticSeverity.Error);

            // A single command should be detected as unknown
            diagnostics.Should().HaveCount(2);

            diagnostics.Should().Contain(d => d.Message == "Could not find command definition for unknown_command",
                "unknown_command is not declared");
            diagnostics.Should().Contain(d => d.Message == "Could not find function definition for unknown_function",
                "unknown_function is not declared");

            // We should have detected the function with a params array as having the correct type
            workspace.Projects.Single().Functions
                .Should().Contain(f => f.YarnName == "function_with_params_array")
                .Which.VariadicParameterType.Should().Be(Types.Number);
        }
    }
}
