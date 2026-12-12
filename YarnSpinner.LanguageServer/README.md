# Yarn Spinner Language Server

A language server for [Yarn Spinner](https://www.yarnspinner.dev) scripts, written in C#. It speaks the [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) on standard input and output.

Yarn Spinner removed this project from its repository in February 2026. This branch (`language-server`) keeps it building against Yarn Spinner releases. It is an unofficial build: it is not made or supported by the Yarn Spinner project.

The current base is Yarn Spinner v3.3.2.

## Download

Each [release](https://github.com/yuna0x0/YarnSpinner-LSP/releases) has one zip for each target:

| Target | File |
| --- | --- |
| Linux x64 | `yarnspinner.languageserver-linux-x64.zip` |
| Linux arm64 | `yarnspinner.languageserver-linux-arm64.zip` |
| macOS x64 | `yarnspinner.languageserver-osx-x64.zip` |
| macOS arm64 | `yarnspinner.languageserver-osx-arm64.zip` |
| Windows x64 | `yarnspinner.languageserver-win-x64.zip` |
| Windows arm64 | `yarnspinner.languageserver-win-arm64.zip` |

The zip holds a self-contained executable at its root: `YarnLanguageServer`, or `YarnLanguageServer.exe` on Windows. It does not need a .NET installation. Start it without arguments.

## Build

Requires the .NET SDK 10.

```bash
dotnet build YarnSpinner.LanguageServer/YarnLanguageServer.csproj
dotnet test YarnSpinner.LanguageServer.Tests/YarnLanguageServer.Tests.csproj
```

To build the release zips, for all targets or for the ones named:

```bash
YarnSpinner.LanguageServer/build-release.sh
YarnSpinner.LanguageServer/build-release.sh -v 3.3.2-lsp.1 osx-arm64 linux-x64
```

The zips are written to `YarnSpinner.LanguageServer/bin/dist`. `-o` sets another directory. Build the macOS targets on macOS, where the .NET SDK signs the executable.

The [Language Server CI](../.github/workflows/language-server-ci.yml) workflow runs the tests on every push to this branch and on pull requests to it. It also builds the Linux x64 executable and runs the check below on it.

To check that an executable starts and answers, and that it ends when its input closes:

```bash
python3 .github/scripts/language-server-smoke-test.py path/to/YarnLanguageServer
```

## Release

A release is one tag of the form `v<Yarn Spinner version>-lsp.<build number>`. The tag must not contain a slash, because clients use the tag as a directory name.

```bash
git tag v3.3.2-lsp.1
git push <fork remote> v3.3.2-lsp.1
```

The [Language Server Release](../.github/workflows/language-server-release.yml) workflow then:

1. checks that the version in the tag is the newest version in `CHANGELOG.md`,
2. runs the language server tests,
3. builds the six zips,
4. starts each executable on a runner of its own platform and checks that it answers,
5. publishes the zips as a pre-release.

Clients that ask for the latest release do not get a pre-release. After testing it, promote it:

```bash
gh release edit v3.3.2-lsp.1 --prerelease=false --latest
```

The file names and the executable name are an interface. Clients find the download by file name, so do not change them.

The workflow can also be started by hand for an existing tag. GitHub offers that only when the workflow file is on the default branch of the repository.

## Move to a new Yarn Spinner version

1. Fetch the upstream tags and merge the new release tag into this branch: `git merge v<new version>`.
2. Build, and fix what the new compiler API changed.
3. Run the tests. `Workspace_BuiltInFunctions_MatchesDefaultLibrary`, `ActionDeclarations_AreAllPresentInLibrary` and `LibraryMethods_AreAllDeclared` fail when `src/Server/Documentation/BuiltInFunctionsAndCommands.ysls.json` and the standard library in `YarnSpinner/StandardLibrary.cs` differ.
4. Read the new entries in `CHANGELOG.md` for changes to the language and to diagnostics, and check them against the server.
5. If upstream added or changed a workflow that runs on tags, check that it does not run for `v*-lsp.*` tags.
6. Update the base version at the top of this file and the list below, then release with a `v<new version>-lsp.1` tag.

## Changes from upstream

`YarnSpinner.LanguageServer` and `YarnSpinner.LanguageServer.Tests` are restored from upstream commit [`97bf4fa`](https://github.com/YarnSpinnerTool/YarnSpinner/commit/97bf4fa418728ea06876e09334bf2b5e3f3080b1), the last commit that has them, on top of upstream v3.3.2. The changes since then:

- Both projects are back in `YarnSpinner.sln` and target .NET 10.
- The `call` statement, which Yarn Spinner 3.3 removed from the grammar, is removed from the semantic tokens and from the keyword completions.
- The voice-over spreadsheet command passes its sources to the compiler as `CompilationJob.Raw`.
- The built-in `format_invariant` function takes a value of any type, as in the standard library.
- Diagnostics from the compiler keep their code (for example `YS0003`).
- The compiler now reports undeclared variables, jumps to unknown nodes and unknown functions itself. Where the server reports the same problem at the same position, with a quick fix, only the server's diagnostic is published.
- Document symbols take the node title from the `title` header. They were named `<unknown>`.
- Completions:
  - `once`, `endonce`, `detour` and `return` are offered as keywords after `<<` and as whole statements.
  - Whole statements and character names are also offered while a word is typed at the start of a line in a node body, and they replace that word. They were offered on an empty line only.
  - Node names are offered after `<<detour`, and after a `<<jump` that is not finished yet.
  - Variables are offered after `<<set`, and identifiers after the `=` or `to` of a `<<set>>` or `<<declare>>` that is not finished yet.
  - A variable, function or enum case replaces the identifier that is being typed. It was inserted after it.
  - Variables whose name starts with `$Yarn.Internal.` are not offered. A variable that exists only because it is being typed is not offered.
  - Command names are not offered while the arguments of a command are typed.
- References and rename:
  - Both work from the title of a node. They worked from a jump or detour only.
  - A declared variable is listed once. It was listed twice at its declaration, and a rename returned two edits for the same range.
- Semantic tokens:
  - Comments are reported as comments. Line breaks were reported instead.
  - A variable in an expression is reported once.
  - The arguments of a command that follow a quoted string are reported at their own position.
  - Tokens do not overlap. Where one token contained another, the inner one is kept.
- Hover:
  - The title of a node, and the destination of a jump or detour, show the node: its headers, the file it is in if that is another file, and its first lines. For a node group, the `when` conditions of its nodes are listed.
  - An enum shows its cases and their values. An enum case shows its enum and its value. Documentation comments (`///`) are shown for both.
- Go to definition:
  - A command or function that is declared in a `.ysls.json` file goes to its entry in that file. An entry that names its own source file and range keeps them.
  - An enum goes to its `<<enum>>` statement and an enum case to its `<<case>>` statement.
  - The destination of a jump or detour to a node group goes to each node of the group. It returned nothing.
- References and rename work for enums and enum cases. A case that is written without the name of its enum (`.Rain`) is matched only when a single enum has a case of that name.
- Code lenses:
  - The reference count of a node counts jumps and detours. For a node group it counted the titles of the other nodes as well.
  - The reference lens uses the command `editor.action.showReferences` with a document URI, a position and the locations of the jumps as arguments. `yarn.showReferences` and the "Show in Graph View" lens (`yarn.showNodeInGraphView`) are commands of the Yarn Spinner extension for Visual Studio Code, which the server cannot run. They are sent only to a client that names itself `Visual Studio Code`, `VSCodium` or `Code - OSS`.
- When a file that the project does not know yet is opened, the project is compiled, so the compiler's diagnostics for it are published at once. They were published after the first edit.
- The server ends when its standard input closes. It ended only on the `exit` notification, so the process kept running when the client crashed or was stopped.
- The `LanguageServerVersion` build property sets the version that the server reports.
- Tests: `ActionDeclarations_AreAllPresentInLibrary` and `LibraryMethods_AreAllDeclared`, which upstream had left unfinished, compare the built-in list with `StandardLibrary`. `Workspace_BuiltInFunctions_MatchesDefaultLibrary` reads the standard library from `StandardLibrary.AllFunctions()`. `Workspaces_WithDefsJsonAndNoProject_FindsCommands` allows the undeclared variable warning `YS0003`. `Workspaces_DocumentSymbols_HaveNodeTitles` is new. `CompletionTests`, `ReferenceTests` and `LanguageServerTests` have new cases for the changes above. `SemanticTokenTests`, `SymbolTests` (with the workspace `TestData/Symbols`), `DefinitionsFileTests` and `EndOfInputStreamTests` are new.
- `build-release.sh`, `.github/scripts/language-server-smoke-test.py`, `.github/workflows/language-server-ci.yml` and `.github/workflows/language-server-release.yml` are new. Upstream's `.github/workflows/release.yml` is removed from this branch: it runs on any tag with two dots, and it publishes NuGet packages.

## License

[MIT](LICENSE.md), as upstream.
