using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Yarn.Compiler;
using Position = OmniSharp.Extensions.LanguageServer.Protocol.Models.Position;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace YarnLanguageServer.Handlers
{
    internal static class ContextExtensions
    {
        public static bool IsChildOfContext(this Antlr4.Runtime.Tree.IParseTree tree, params System.Type[] parentContextTypes)
        {
            foreach (var type in parentContextTypes)
            {
                if (TryGetAncestorOfType(tree, type, out _))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsChildOfContext<T>(this Antlr4.Runtime.Tree.IParseTree tree)
            where T : Antlr4.Runtime.ParserRuleContext
        {
            return IsChildOfContext<T>(tree, out _);
        }

        public static bool IsChildOfContext<T>(this Antlr4.Runtime.Tree.IParseTree tree, [NotNullWhen(true)] out T? result)
            where T : Antlr4.Runtime.ParserRuleContext
        {
            if (TryGetAncestorOfType(tree, typeof(T), out var ancestor))
            {
                result = (T)ancestor;
                return true;
            }
            else
            {
                result = default;
                return false;
            }
        }
        private static bool TryGetAncestorOfType(this Antlr4.Runtime.Tree.IParseTree tree, System.Type type, [NotNullWhen(true)] out Antlr4.Runtime.ParserRuleContext? result)
        {

            while (tree != null)
            {
                if (type.IsAssignableFrom(tree.Payload.GetType()))
                {
                    result = (Antlr4.Runtime.ParserRuleContext)tree;
                    return true;
                }

                tree = tree.Parent;
            }

            result = default;

            return false;
        }
    }

    internal class CompletionHandler : ICompletionHandler
    {
        private readonly Workspace workspace;
        private List<CompletionItem> statementCompletions;
        private List<CompletionItem> keywordCompletions;

        public CompletionHandler(Workspace workspace)
        {
            this.workspace = workspace;

            this.statementCompletions = new List<CompletionItem>()
            {
                new CompletionItem
                {
                    Label = "if statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "If statements selects a block of statements to present based on the value of an expression.",
                    InsertText = "<<if ${1:expression}>>\n    ${2}\n<<endif>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "jump command",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Jump to another node",
                    InsertText = "<<jump ${1:node}>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "elseif statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Else if statements are used with if statements to present content based on a different condition.",
                    InsertText = "<<elseif ${1:expression}>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "else statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Else statements are used with if statements to present an alternate path",
                    InsertText = "<<else>>",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "endif statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Endif ends an if, else, or else if statement",
                    InsertText = "<<endif>>",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "declare statement",
                    Kind = CompletionItemKind.Snippet,
                    InsertText = "<<declare ${1:\\$variable} = ${2:value} as ${3:type}>>",
                    Documentation = "Declares a variable with a name, an initial value, and optionally a type.\nIf you don't provide a type it will instead be inferred.",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "set statement",
                    Kind = CompletionItemKind.Snippet,
                    InsertText = "<<set ${1:\\$variable} to ${2:value}>>",
                    Documentation = "Set assigns the value of the expression to a variable",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "stop command",
                    Kind = CompletionItemKind.Function,
                    InsertText = "stop",
                    Documentation = "Stop ends the current dialogue.",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem{
                    Label = "enum declaration",
                    Documentation = "Create a new enum type.",
                    Kind = CompletionItemKind.Snippet,
                    InsertText = "<<enum ${1:NewEnumType}>>\n    <<case ${2:EnumCase}>>\n<<endenum>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                    InsertTextMode = InsertTextMode.AdjustIndentation,
                },
                new CompletionItem
                {
                    Label = "once statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Once statements run their content only the first time they are reached.",
                    InsertText = "<<once>>\n    ${1}\n<<endonce>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "endonce statement",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Endonce ends a once statement",
                    InsertText = "<<endonce>>",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "detour command",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Detour to another node, and come back when it ends or returns",
                    InsertText = "<<detour ${1:node}>>",
                    InsertTextFormat = InsertTextFormat.Snippet,
                },
                new CompletionItem
                {
                    Label = "return command",
                    Kind = CompletionItemKind.Snippet,
                    Documentation = "Return to the node that detoured to this one",
                    InsertText = "<<return>>",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
            };

            this.keywordCompletions = new List<CompletionItem> {
                new CompletionItem
                {
                    Label = "if",
                    Kind = CompletionItemKind.Keyword,
                    Documentation = "If statements selects a block of statements to present based on the value of an expression.",
                    InsertText = "if",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "jump",
                    Kind = CompletionItemKind.Keyword,
                    Documentation = "Jump to another node",
                    InsertText = "jump",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "elseif",
                    Kind = CompletionItemKind.Keyword,
                    Documentation = "Else if statements are used with if statements to present content based on a different condition.",
                    InsertText = "elseif",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "else",
                    Kind = CompletionItemKind.Keyword,
                    Documentation = "Else statements are used with if statements to present an alternate path",
                    InsertText = "else",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "endif",
                    Kind = CompletionItemKind.Keyword,
                    Documentation = "Endif ends an if, else, or else if statement",
                    InsertText = "endif",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "declare",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "declare",
                    Documentation = "Declares a variable with a name, an initial value, and optionally a type.\nIf you don't provide a type it will instead be inferred.",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "set",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "set",
                    Documentation = "Set assigns the value of the expression to a variable",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem{
                    Label = "enum",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "enum",
                    Documentation = "Enums are collections of predefined values.",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem{
                    Label = "case",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "case",
                    Documentation = new MarkupContent{ Kind=MarkupKind.Markdown, Value= "`case` creates a new member in an enum." },
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem{
                    Label = "endenum",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "endenum",
                    Documentation = new MarkupContent{ Kind=MarkupKind.Markdown, Value= "`endenum` ends an enum declaration." },
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "once",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "once",
                    Documentation = "Once statements run their content only the first time they are reached.",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "endonce",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "endonce",
                    Documentation = "Endonce ends a once statement",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "detour",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "detour",
                    Documentation = "Detour to another node, and come back when it ends or returns",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
                new CompletionItem
                {
                    Label = "return",
                    Kind = CompletionItemKind.Keyword,
                    InsertText = "return",
                    Documentation = "Return to the node that detoured to this one",
                    InsertTextFormat = InsertTextFormat.PlainText,
                },
            };
        }

        public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
        {
            var documentUri = request.TextDocument.Uri.ToUri();
            Project? project = workspace.GetProjectsForUri(documentUri).FirstOrDefault();
            YarnFileData? yarnFile = project?.GetFileData(documentUri);

            if (project == null || yarnFile == null)
            {
                // We can't find the file or its project. Return an empty list
                // of completions.
                return Task.FromResult(new CompletionList());
            }

            var startOfLine = request.Position with
            {
                Character = 0,
            };

            // The text that has been typed on this line, without its
            // indentation.
            var typedText = yarnFile.GetRange(new Range(startOfLine, request.Position)).TrimStart();

            // A single word at the start of a line in a node's body may be the
            // start of a statement or of a character name. Clients ask for
            // completions as the word is typed, so it is treated like an empty
            // line, and the completions replace the word.
            var isWordAtStartOfBodyLine = typedText.Length > 0
                && typedText.All(c => char.IsLetterOrDigit(c) || c == '_')
                && yarnFile.NodeInfos.Any(n => n.BodyStartLine <= request.Position.Line && request.Position.Line <= n.BodyEndLine);

            if (typedText.Length == 0 || isWordAtStartOfBodyLine)
            {
                // There are no tokens on this line, or only the start of a
                // word. Offer to code-complete full statements, or character
                // names.
                var statementCompletions = new List<CompletionItem>();

                var replacementRange = new Range(
                    request.Position with { Character = request.Position.Character - typedText.Length },
                    request.Position);

                var cursorLineIndex = request.Position.Line;

                // Build a list of character names, sorted by distance from the
                // cursor.
                //
                // To do this, get all (character name, line index) pairs from
                // all nodes in the file, calculate the distance from the line
                // they appear on from the current position, group them by name,
                // pick the closest one of each name, and then finally sort the
                // list by distance.
                var charactersByDistance = yarnFile.NodeInfos
                    .SelectMany(ni => ni.CharacterNames)
                    .Select(c => (c.name, Distance: System.Math.Abs(cursorLineIndex - c.lineIndex)))
                    .GroupBy(c => c.name)
                    .Select(group => group.MinBy(c => c.Distance))
                    .OrderBy(c => c.Distance);

                foreach (var (name, distance) in charactersByDistance)
                {
                    var newText = $"{name}: ";
                    statementCompletions.Add(new CompletionItem
                    {
                        Label = name,
                        Kind = CompletionItemKind.Text,
                        InsertText = newText,
                        Documentation = "Add a character name",
                        InsertTextFormat = InsertTextFormat.PlainText,
                        TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
                        {
                            NewText = newText,
                            Range = replacementRange,
                        }),
                    });
                }

                // giving every special command the requisite text edit range
                foreach (var cmd in this.statementCompletions)
                {
                    statementCompletions.Add(cmd with
                    {
                        TextEdit = new TextEditOrInsertReplaceEdit(
                            new TextEdit
                            {
                                NewText = cmd?.InsertText ?? string.Empty,
                                Range = replacementRange,
                            }
                        ),
                    });
                }

                return Task.FromResult(new CompletionList(statementCompletions));
            }

            var context = ParseTreeFromPosition(yarnFile.ParseTree, request.Position.Character, request.Position.Line + 1);

            if (yarnFile.TryGetRawToken(request.Position, out var tokenIndexAtRequestPosition) == false
                || tokenIndexAtRequestPosition < 0
                || tokenIndexAtRequestPosition >= yarnFile.Tokens.Count)
            {
                // We don't know what completions to offer for here.
                return Task.FromResult(new CompletionList());
            }

            var tokenAtRequestPosition = yarnFile.Tokens[tokenIndexAtRequestPosition];

            var tokensOnLine = new List<Antlr4.Runtime.IToken>() { tokenAtRequestPosition };
            {
                int tokenIndex = tokenIndexAtRequestPosition - 1;
                while (tokenIndex >= 0)
                {
                    var priorToken = yarnFile.Tokens[tokenIndex];
                    if (priorToken.Line != tokenAtRequestPosition.Line) { break; }

                    if (priorToken.Channel != Antlr4.Runtime.Lexer.Hidden)
                    {
                        tokensOnLine.Insert(0, priorToken);
                    }
                    tokenIndex -= 1;
                }
            }

            var rangeOfTokenAtRequestPosition = PositionHelper.GetRange(yarnFile.LineStarts, tokenAtRequestPosition);
            if (tokenAtRequestPosition.Type == YarnSpinnerLexer.COMMAND_END
                || tokenAtRequestPosition.Type == YarnSpinnerLexer.RPAREN
                || tokenAtRequestPosition.Type == YarnSpinnerLexer.EXPRESSION_END)
            {
                rangeOfTokenAtRequestPosition = rangeOfTokenAtRequestPosition.CollapseToStart(); // don't replace closing braces
            }

            var results = new List<CompletionItem>();

            // The identifier that is being typed at the request position, if
            // there is one. Identifier completions replace it.
            var identifierRange = GetRangeOfIdentifierBefore(yarnFile, request.Position);
            var typedIdentifier = yarnFile.GetRange(identifierRange);

            // The tokens on this line that come before that identifier.
            var identifierStartOffset = PositionHelper.GetOffset(yarnFile.LineStarts, identifierRange.Start);
            var precedingTokens = tokensOnLine
                .Where(t => t.Channel != YarnSpinnerLexer.Hidden && t.StopIndex < identifierStartOffset)
                .ToList();
            var previousTokenType = precedingTokens.LastOrDefault()?.Type;

            // The keyword of the command that the request position is in.
            var commandStartIndex = precedingTokens.FindLastIndex(t => t.Type == YarnSpinnerLexer.COMMAND_START);
            var commandKeywordType = commandStartIndex >= 0 && commandStartIndex + 1 < precedingTokens.Count
                ? precedingTokens[commandStartIndex + 1].Type
                : (int?)null;

            var vocabulary = YarnSpinnerLexer.DefaultVocabulary;
            var tokenName = vocabulary.GetSymbolicName(tokenAtRequestPosition.Type);

            void ExpandRangeToEndOfPreviousTokenOfType(int tokenType, int startIndex, ref Range range)
            {
                var startToken = yarnFile.Tokens[startIndex];
                var current = startToken;
                var index = startIndex;
                while (index >= 0 && current.Line == startToken.Line)
                {
                    if (current.Type == tokenType)
                    {
                        var newRange = new Range
                        {
                            End = range.End,
                            Start = PositionHelper.GetPosition(yarnFile.LineStarts, current.StopIndex + 1),
                        };
                        range = newRange;
                        return;
                    }

                    current = yarnFile.Tokens[--index];
                }
            }

            // The 'jump' or 'detour' keyword on this line, if there is one.
            // A statement that is still being typed may not be parsed as a
            // jump statement, so the tokens are checked as well as the parse
            // tree.
            var destinationKeywordToken = tokensOnLine.LastOrDefault(t =>
                t.Type == YarnSpinnerLexer.COMMAND_JUMP || t.Type == YarnSpinnerLexer.COMMAND_DETOUR);
            var isTypingDestination = destinationKeywordToken != null
                && tokenAtRequestPosition.Type != YarnSpinnerLexer.COMMAND_JUMP
                && tokenAtRequestPosition.Type != YarnSpinnerLexer.COMMAND_DETOUR
                && tokensOnLine.Any(t => t.Type == YarnSpinnerLexer.EXPRESSION_START) == false;

            if (isTypingDestination || (context?.IsChildOfContext<YarnSpinnerParser.Jump_statementContext>() ?? false))
            {
                // We're in the middle of a jump or detour statement. Expand
                // the replacement range to the end of the '<<jump' or
                // '<<detour', and offer the list of nodes.
                ExpandRangeToEndOfPreviousTokenOfType(
                    destinationKeywordToken?.Type ?? YarnSpinnerLexer.COMMAND_JUMP,
                    tokenIndexAtRequestPosition,
                    ref rangeOfTokenAtRequestPosition);

                // Add a ' ' after the keyword token
                rangeOfTokenAtRequestPosition = rangeOfTokenAtRequestPosition with
                {
                    Start = rangeOfTokenAtRequestPosition.Start with
                    {
                        Character = rangeOfTokenAtRequestPosition.Start.Character + 1
                    }
                };

                GetNodeNameCompletions(
                    project,
                    request,
                    rangeOfTokenAtRequestPosition,
                    results
                );
            }
            else if (context?.IsChildOfContext(
                typeof(YarnSpinnerParser.ExpressionContext),
                typeof(YarnSpinnerParser.If_clauseContext),
                typeof(YarnSpinnerParser.Else_if_clauseContext)
            ) ?? false)
            {
                // We're in the middle of an expression. Offer identifier completions.
                GetIdentifierCompletions(project, identifierRange, typedIdentifier, results, IdentifierTypes.All);
            }
            else if (commandKeywordType == YarnSpinnerLexer.COMMAND_SET
                || commandKeywordType == YarnSpinnerLexer.COMMAND_DECLARE)
            {
                // We're in the middle of a set or declare statement. A
                // statement that is still being typed may not be parsed as
                // one, so this is decided from the tokens.
                if (previousTokenType == YarnSpinnerLexer.COMMAND_SET)
                {
                    // The previous token was the 'set' command. Offer variable
                    // name completions.
                    GetIdentifierCompletions(project, identifierRange, typedIdentifier, results, IdentifierTypes.StoredVariable);
                }
                else if (previousTokenType == YarnSpinnerLexer.OPERATOR_ASSIGNMENT)
                {
                    // The previous token was the 'equals' token. Offer all
                    // identifier completions.
                    GetIdentifierCompletions(project, identifierRange, typedIdentifier, results, IdentifierTypes.All);
                }
            }
            else
            {
                switch (tokensOnLine.Where(t => t.Channel != YarnSpinnerLexer.Hidden).LastOrDefault()?.Type)
                {
                    case YarnSpinnerLexer.COMMAND_START:
                        {
                            // The token we're at is the start of a command
                            // statement. Collapse our replacement range to the end
                            // of that token.
                            rangeOfTokenAtRequestPosition = rangeOfTokenAtRequestPosition.CollapseToEnd();
                            GetCommandCompletions(request, rangeOfTokenAtRequestPosition, results);

                            break;
                        }

                    case YarnSpinnerLexer.COMMAND_TEXT:
                        {
                            // The token we're at is in the middle of a command
                            // statement. Expand our range to the end of our
                            // starting command token, so that the results we send
                            // back can be filtered.
                            ExpandRangeToEndOfPreviousTokenOfType(YarnSpinnerLexer.COMMAND_START, tokenIndexAtRequestPosition, ref rangeOfTokenAtRequestPosition);

                            var commandTextSoFar = yarnFile.GetRange(new Range(rangeOfTokenAtRequestPosition.Start, request.Position));
                            if (commandTextSoFar.TrimStart().Any(char.IsWhiteSpace))
                            {
                                // The name of the command is complete, and its
                                // arguments are being typed. Command names
                                // are not wanted here.
                                break;
                            }

                            GetCommandCompletions(request, rangeOfTokenAtRequestPosition, results);

                            break;
                        }

                    // inline expressions, if, and elseif are the same thing
                    case YarnSpinnerLexer.EXPRESSION_START:
                    case YarnSpinnerLexer.COMMAND_IF:
                    case YarnSpinnerLexer.COMMAND_ELSEIF:
                        {
                            GetIdentifierCompletions(project, identifierRange, typedIdentifier, results, IdentifierTypes.All);

                            break;
                        }
                }
            }

            return Task.FromResult(new CompletionList(results));
        }

        private static void GetNodeNameCompletions(Project project, CompletionParams request, Range indexTokenRange, List<CompletionItem> results)
        {
            foreach (var node in project.Nodes)
            {
                if (node.UniqueTitle == null || node.File == null)
                {
                    continue;
                }

                if (node.NodeGroupName != null)
                {
                    // Don't offer completions for specific nodes in a node
                    // group; instead, we'll generate completion items for each
                    // node group as a whole
                    continue;
                }

                results.Add(new CompletionItem
                {
                    Label = node.UniqueTitle,
                    Kind = CompletionItemKind.Method,
                    Detail = System.IO.Path.GetFileName(node.File.Uri.AbsolutePath),
                    TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
                    {
                        NewText = node.UniqueTitle,
                        Range = new Range
                        {
                            Start = indexTokenRange.Start,
                            End = request.Position,
                        },
                    }),
                });
            }

            foreach (var nodeGroupName in project.NodeGroupNames)
            {
                results.Add(new CompletionItem
                {
                    Label = nodeGroupName,
                    Kind = CompletionItemKind.Method,
                    Detail = "Node group",
                    TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
                    {
                        NewText = nodeGroupName,
                        Range = new Range
                        {
                            Start = indexTokenRange.Start,
                            End = request.Position,
                        },
                    }),
                });
            }
        }

        [Flags]
        enum IdentifierTypes
        {
            None = 0,
            Function = 1,
            StoredVariable = 2,
            SmartVariable = 4,
            EnumCases = 8,
            All = ~0,
        }

        /// <summary>
        /// Gets the range of the identifier that ends at <paramref
        /// name="position"/>.
        /// </summary>
        /// <param name="yarnFile">The file to look in.</param>
        /// <param name="position">The position that the identifier ends
        /// at.</param>
        /// <returns>The range of the identifier, which is empty if no
        /// identifier ends at the position.</returns>
        private static Range GetRangeOfIdentifierBefore(YarnFileData yarnFile, Position position)
        {
            var lineSoFar = yarnFile.GetRange(new Range(position with { Character = 0 }, position));

            var start = lineSoFar.Length;
            while (start > 0)
            {
                var c = lineSoFar[start - 1];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '$')
                {
                    start -= 1;
                }
                else
                {
                    break;
                }
            }

            return new Range(position with { Character = start }, position);
        }

        private static void GetIdentifierCompletions(Project project, Range indexTokenRange, string typedIdentifier, List<CompletionItem> results, IdentifierTypes identifierTypes)
        {
            System.Text.StringBuilder builder = new();

            if (identifierTypes.HasFlag(IdentifierTypes.Function))
            {
                foreach (var function in project.Functions.DistinctBy(f => f.YarnName))
                {
                    builder.Append(function.YarnName);
                    builder.Append('(');

                    var parameters = new List<string>();
                    int i = 1;
                    foreach (var param in function.Parameters)
                    {
                        if (param.IsParamsArray)
                        {
                            parameters.Add($"${{{i}:{param.Name}...}}");
                        }
                        else
                        {
                            parameters.Add($"${{{i}:{param.Name}}}");
                        }

                        i++;
                    }

                    builder.Append(string.Join(", ", parameters));

                    builder.Append(')');

                    results.Add(new CompletionItem
                    {
                        Label = function.YarnName,
                        Kind = CompletionItemKind.Function,
                        Documentation = function.Documentation,

                        // would be good in the future to also show the return type but we don't know that at this stage, something for the future
                        Detail = (function.SourceFileUri?.AbsolutePath == null || function.IsBuiltIn) ? null : System.IO.Path.GetFileName(function.SourceFileUri.AbsolutePath),
                        TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit { NewText = builder.ToString(), Range = indexTokenRange }),
                        InsertTextFormat = InsertTextFormat.Snippet,
                    });
                    builder.Clear();
                }
            }

            var allowStored = identifierTypes.HasFlag(IdentifierTypes.StoredVariable);
            var allowSmart = identifierTypes.HasFlag(IdentifierTypes.SmartVariable);
            if (identifierTypes.HasFlag(IdentifierTypes.StoredVariable) || identifierTypes.HasFlag(IdentifierTypes.SmartVariable))
            {
                foreach (var variable in project.Variables)
                {
                    if (variable.Name.StartsWith("$Yarn.Internal.", StringComparison.Ordinal))
                    {
                        // The compiler creates these variables for its own
                        // use. They are not meant to be written in a script.
                        continue;
                    }

                    if (variable.IsImplicit && variable.Name == typedIdentifier)
                    {
                        // This variable may exist only because it is being
                        // typed right now.
                        continue;
                    }

                    var isSmart = variable.IsInlineExpansion;
                    var isStored = !variable.IsInlineExpansion;

                    if (isStored && !allowStored) { continue; }
                    if (isSmart && !allowSmart) { continue; }

                    results.Add(new CompletionItem
                    {
                        Label = variable.Name,
                        Kind = CompletionItemKind.Variable,
                        Documentation = variable.Description,
                        Detail = variable.Type.Name,
                        TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit { NewText = variable.Name, Range = indexTokenRange }),
                        InsertTextFormat = InsertTextFormat.PlainText,
                    });
                }
            }

            if (identifierTypes.HasFlag(IdentifierTypes.EnumCases))
            {
                foreach (var userEnum in project.Enums)
                {
                    foreach (var enumCase in userEnum.EnumCases)
                    {
                        var fullName = userEnum.Name + "." + enumCase.Key;
                        results.Add(new CompletionItem
                        {
                            Label = fullName,
                            Kind = CompletionItemKind.EnumMember,
                            Documentation = enumCase.Value.Description,
                            TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
                            {
                                NewText = fullName,
                                Range = indexTokenRange
                            }),
                            InsertTextFormat = InsertTextFormat.PlainText,
                        });
                    }
                }
            }
        }

        private void GetCommandCompletions(CompletionParams request, Range indexTokenRange, List<CompletionItem> results)
        {
            // Add keyword completions
            foreach (var keyword in keywordCompletions)
            {
                results.Add(keyword with
                {
                    TextEdit = new TextEditOrInsertReplaceEdit(
                        new TextEdit
                        {
                            NewText = keyword?.InsertText ?? string.Empty,
                            Range = new Range(indexTokenRange.Start, request.Position),
                        }
                    ),
                });
            }

            var uri = request.TextDocument.Uri;
            var project = workspace.GetProjectsForUri(uri).First();

            // adding any known commands
            System.Text.StringBuilder builder = new();
            foreach (var cmd in project.Commands.DistinctBy(c => c.YarnName))
            {
                builder.Append(cmd.YarnName);

                int i = 1;
                foreach (var param in cmd.Parameters)
                {
                    if (param.IsParamsArray)
                    {
                        builder.Append($" ${{{i}:{param.Name}...}}");
                    }
                    else
                    {
                        builder.Append($" ${{{i}:{param.Name}}}");
                    }

                    i++;
                }

                string detailText = cmd.IsBuiltIn ? "(built-in)"
                    : (cmd.SourceFileUri == null || cmd.IsBuiltIn)
                        ? $"{cmd.ImplementationName}"
                        : $"{cmd.ImplementationName} ({System.IO.Path.GetFileName(cmd.SourceFileUri.AbsolutePath)})";

                results.Add(new CompletionItem
                {
                    Label = cmd.YarnName,
                    Kind = CompletionItemKind.Function,
                    Documentation = cmd.Documentation,
                    Detail = detailText,
                    TextEdit = new TextEditOrInsertReplaceEdit(new TextEdit
                    {
                        NewText = builder.ToString(),
                        Range = new Range
                        {
                            Start = indexTokenRange.Start,
                            End = request.Position,
                        },
                    }),
                    InsertTextFormat = InsertTextFormat.Snippet,
                });
                builder.Clear();
            }
        }

        public static readonly HashSet<int> PreferedRules = new()
        {
            YarnSpinnerParser.RULE_command_statement,
            YarnSpinnerParser.RULE_variable,
            YarnSpinnerParser.RULE_function_call,
            YarnSpinnerParser.RULE_function_call,
            YarnSpinnerParser.RULE_jump_statement,

            // YarnSpinnerLexer.FUNC_ID,
            // YarnSpinnerLexer.COMMAND_NAME,
            // YarnSpinnerLexer.ID,
            // YarnSpinnerLexer.VAR_ID
        };

        public static readonly HashSet<int> IgnoredTokens = new()
        {
            YarnSpinnerLexer.OPERATOR_ASSIGNMENT,
            YarnSpinnerLexer.OPERATOR_MATHS_ADDITION,
            YarnSpinnerLexer.OPERATOR_MATHS_ADDITION_EQUALS,
            YarnSpinnerLexer.OPERATOR_MATHS_DIVISION,
            YarnSpinnerLexer.OPERATOR_MATHS_DIVISION_EQUALS,
            YarnSpinnerLexer.OPERATOR_MATHS_SUBTRACTION,
            YarnSpinnerLexer.OPERATOR_MATHS_SUBTRACTION_EQUALS,
            YarnSpinnerLexer.OPERATOR_MATHS_MULTIPLICATION,
            YarnSpinnerLexer.OPERATOR_MATHS_MULTIPLICATION_EQUALS,
            YarnSpinnerLexer.OPERATOR_MATHS_MODULUS,
            YarnSpinnerLexer.OPERATOR_MATHS_MODULUS_EQUALS,
            YarnSpinnerLexer.OPERATOR_LOGICAL_NOT,
            YarnSpinnerLexer.OPERATOR_LOGICAL_NOT_EQUALS,
            YarnSpinnerLexer.LPAREN,
            YarnSpinnerLexer.RPAREN,
            YarnSpinnerLexer.SHORTCUT_ARROW,
            YarnSpinnerLexer.TEXT,
            YarnSpinnerLexer.EXPRESSION_START,
            YarnSpinnerLexer.HASHTAG,
            YarnSpinnerLexer.COMMAND_TEXT,
            YarnSpinnerLexer.INDENT,
            YarnSpinnerLexer.DEDENT,
            YarnSpinnerLexer.WHITESPACE,
            YarnSpinnerLexer.NUMBER,
            YarnSpinnerLexer.STRING,
            YarnSpinnerLexer.BODY_END,
            YarnSpinnerLexer.COMMAND_START,
            YarnSpinnerLexer.COMMAND_END,
            YarnSpinnerLexer.FUNC_ID, // This and var id ideally taken care of with rules
            YarnSpinnerLexer.VAR_ID,
        };

        public static readonly Dictionary<string, string> UserFriendlyTokenText = new()
        {
            { "COMMAND_IF", "if" },
            { "COMMAND_ELSEIF", "elseif" },
            { "COMMAND_ELSE", "else" },
            { "COMMAND_SET", "set" },
            { "COMMAND_ENDIF", "endif" },
            { "COMMAND_DECLARE", "declare" },
            { "COMMAND_JUMP", "jump " },
            { "KEYWORD_FALSE", "false" },
            { "KEYWORD_TRUE", "true" },
            { "KEYWORD_NULL", "null" },
        };

        public static readonly Dictionary<string, string> TokenSnippets = new()
        {
            { "COMMAND_SET", "set \\$$1 to ${2:value}" },
            { "COMMAND_DECLARE", "declare \\$$1 to ${2:value}" },
        };

        /// <summary>
        /// Checks to see if a parse rule context of type <typeparamref
        /// name="T"/> is an ancestor of <paramref name="tree"/>.
        /// </summary>
        /// <typeparam name="T">A type of <see
        /// cref="Antlr4.Runtime.ParserRuleContext"/>. </typeparam>
        /// <param name="tree">The tree to check.</param>
        /// <returns>true if any parent of <paramref name="tree"/> is of type
        /// <typeparamref name="T"/>.</returns>
        public static bool IsChildOfContext<T>(Antlr4.Runtime.Tree.IParseTree tree)
            where T : Antlr4.Runtime.ParserRuleContext
        {
            var type = typeof(T);
            var current = tree;
            while (current != null)
            {
                if (type.IsAssignableFrom(tree.Payload.GetType()))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        public static Antlr4.Runtime.Tree.IParseTree? ParseTreeFromPosition(Antlr4.Runtime.Tree.IParseTree root, int column, int row)
        {
            if (root is Antlr4.Runtime.Tree.ITerminalNode terminal)
            {
                var token = terminal.Symbol;
                if (token.Line != row)
                {
                    return null;
                }

                var tokenStop = token.Column + (token.StopIndex - token.StartIndex + 1);
                if (token.Column <= column && tokenStop >= column)
                {
                    return terminal;
                }

                return null;
            }
            else if (root is Antlr4.Runtime.ParserRuleContext context)
            {
                if (context.Start == null || context.Stop == null)
                { // Invalid tree?
                    return null;
                }

                if (context.Start.Line > row || (context.Start.Line == row && column < context.Start.Column))
                {
                    return null;
                }

                var tokenStop = context.Stop.Column + (context.Stop.StopIndex - context.Stop.StartIndex + 1);
                if (context.Stop.Line < row || (context.Stop.Line == row && tokenStop < column))
                {
                    return null;
                }

                if (context.ChildCount > 0)
                {
                    foreach (var child in context.children)
                    {
                        var result = ParseTreeFromPosition(child, column, row);
                        if (result != null)
                        {
                            return result;
                        }
                    }
                }

                return context;
            }
            else
            {
                return null;
            }
        }

        public CompletionRegistrationOptions GetRegistrationOptions(CompletionCapability capability, ClientCapabilities clientCapabilities)
        {
            return new CompletionRegistrationOptions
            {
                DocumentSelector = Utils.YarnDocumentSelector,
                TriggerCharacters = new Container<string>(new List<string> { "$", "<", " ", "{" }),
                AllCommitCharacters = new Container<string>(new List<string> { " " }), // maybe >> or }
            };
        }
    }
}
