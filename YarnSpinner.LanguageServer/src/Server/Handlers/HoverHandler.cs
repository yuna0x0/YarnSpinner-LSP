using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YarnLanguageServer.Handlers
{
    internal class HoverHandler : IHoverHandler
    {
        private readonly Workspace workspace;

        public HoverHandler(Workspace workspace)
        {
            this.workspace = workspace;
        }

        public Task<Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
        {
            var uri = request.TextDocument.Uri.ToUri();
            var project = workspace.GetProjectsForUri(uri).FirstOrDefault();
            var yarnFile = project?.GetFileData(uri);

            if (yarnFile == null || project == null)
            {
                return Task.FromResult<Hover?>(null);
            }

            (var tokenType, var token) = yarnFile.GetTokenAndType(request.Position);

            if (token == null)
            {
                // It is not a node, command, variable or function. It may
                // be an enum or one of its cases.
                var enumSymbol = EnumSymbols.Find(project, yarnFile, request.Position);

                if (enumSymbol == null)
                {
                    return Task.FromResult<Hover?>(null);
                }

                return Task.FromResult<Hover?>(new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(
                        new MarkupContent
                        {
                            Kind = MarkupKind.Markdown,
                            Value = EnumSymbols.GetDescription(project, enumSymbol),
                        }),
                    Range = PositionHelper.GetRange(yarnFile.LineStarts, enumSymbol.Token),
                });
            }

            switch (tokenType)
            {
                case YarnSymbolType.Command:
                case YarnSymbolType.Function:
                    var definitions = project.FindActions(token.Text, ActionType.Command).Concat(project.FindActions(token.Text, ActionType.Function));
                    if (definitions.Any())
                    {
                        var definition = definitions.First();

                        var content = new List<MarkedString>();
                        content.Add(new MarkedString("text", definition.YarnName));

                        if (definition.Signature != null)
                        {
                            content.Add(new MarkedString(definition.Language, definition.Signature));
                        }

                        if (definition.Documentation != null)
                        {
                            content.Add(new MarkedString("text", definition.Documentation ?? string.Empty));
                        }

                        var result = new Hover
                        {
                            Contents = new MarkedStringsOrMarkupContent(
                                content.ToArray()),
                            Range = PositionHelper.GetRange(yarnFile.LineStarts, token),
                        };
                        return Task.FromResult<Hover?>(result);
                    }

                    break;

                case YarnSymbolType.Variable:
                    var variableDeclarations = project.FindVariables(token.Text);
                    if (variableDeclarations.Any())
                    {
                        var declaration = variableDeclarations
                            .OrderBy(v =>
                                v.SourceFileName == request.TextDocument.Uri ? // definitions in the current file get priority
                                    Math.Abs(token.Line - v.Range.Start.Line) // within a file, closest definition wins
                                    : 100_000) // don't care what order out of current file definitions come in
                            .First();

                        DeclarationHelper.GetDeclarationInfo(declaration, out var type, out var defaultValue);

                        bool isSmartVariable = declaration.IsInlineExpansion;

                        var descriptionBuilder = new System.Text.StringBuilder()
                            .AppendLine($"{(isSmartVariable ? "Smart Variable" : "Variable")}: `{declaration.Name ?? "(unknown)"} : {type}`")
                            .AppendLine()
                            .AppendLine(declaration.Description)
                            .AppendLine();

                        if (isSmartVariable && declaration.InitialValueParserContext != null)
                        {
                            descriptionBuilder.AppendFormat($"Value: `{declaration.InitialValueParserContext.GetTextWithWhitespace()}`");
                        }
                        else
                        {
                            descriptionBuilder.Append($"Initial value: `{defaultValue}`");
                        }

                        var description = descriptionBuilder.ToString();

                        var result = new Hover
                        {
                            Contents = new MarkedStringsOrMarkupContent(
                                new MarkupContent
                                {
                                    Kind = MarkupKind.Markdown,
                                    Value = description,
                                }
                            ),
                            Range = PositionHelper.GetRange(yarnFile.LineStarts, token),
                        };
                        return Task.FromResult<Hover?>(result);
                    }

                    break;

                case YarnSymbolType.Node:
                    var nodeDescription = GetNodeDescription(project, yarnFile, token.Text);
                    if (nodeDescription != null)
                    {
                        var result = new Hover
                        {
                            Contents = new MarkedStringsOrMarkupContent(
                                new MarkupContent
                                {
                                    Kind = MarkupKind.Markdown,
                                    Value = nodeDescription,
                                }),
                            Range = PositionHelper.GetRange(yarnFile.LineStarts, token),
                        };
                        return Task.FromResult<Hover?>(result);
                    }

                    break;

                case YarnSymbolType.Unknown:
                    break;
            }

            return Task.FromResult<Hover?>(null);
        }

        /// <summary>
        /// Gets the text to show when the pointer is over the title of a
        /// node, or over the destination of a jump or detour.
        /// </summary>
        /// <param name="project">The project to find the node in.</param>
        /// <param name="currentFile">The file that the request is
        /// for.</param>
        /// <param name="title">The title of the node, as written in the
        /// script.</param>
        /// <returns>Markdown text, or <see langword="null"/> if the project
        /// has no node with this title.</returns>
        private static string? GetNodeDescription(Project project, YarnFileData currentFile, string title)
        {
            var nodes = project.Nodes.Where(n => n.SourceTitle == title).ToList();

            if (nodes.Count == 0)
            {
                return null;
            }

            string? GetOtherFileName(NodeInfo node)
            {
                if (node.File == null || node.File.Uri == currentFile.Uri)
                {
                    return null;
                }

                return System.IO.Path.GetFileName(node.File.Uri.LocalPath);
            }

            var builder = new System.Text.StringBuilder();

            if (nodes.Count > 1)
            {
                // The nodes of a node group share a title.
                builder.AppendLine($"Node group: `{title}` ({nodes.Count} nodes)").AppendLine();

                foreach (var node in nodes)
                {
                    var conditions = node.WhenConditions.Select(condition => $"`when: {condition}`").ToList();
                    var item = conditions.Count > 0 ? string.Join(", ", conditions) : "No `when` header";

                    var otherFileName = GetOtherFileName(node);
                    if (otherFileName != null)
                    {
                        item += $" (`{otherFileName}`)";
                    }

                    builder.AppendLine($"- {item}");
                }

                return builder.ToString();
            }

            var singleNode = nodes[0];

            builder.AppendLine($"Node: `{title}`");

            var fileName = GetOtherFileName(singleNode);
            if (fileName != null)
            {
                builder.AppendLine().AppendLine($"File: `{fileName}`");
            }

            var otherHeaders = singleNode.Headers
                .Where(h => h.Key != "title")
                .Select(h => $"{h.Key}: {h.Value}")
                .Concat(singleNode.WhenConditions.Select(condition => $"when: {condition}"))
                .ToList();
            if (otherHeaders.Count > 0)
            {
                builder.AppendLine();
                foreach (var header in otherHeaders)
                {
                    builder.AppendLine($"- `{header}`");
                }
            }

            if (string.IsNullOrWhiteSpace(singleNode.PreviewText) == false)
            {
                builder.AppendLine()
                    .AppendLine("```yarn")
                    .AppendLine(singleNode.PreviewText)
                    .AppendLine("```");
            }

            return builder.ToString();
        }

        public HoverRegistrationOptions GetRegistrationOptions(HoverCapability capability, ClientCapabilities clientCapabilities)
        {
            return new HoverRegistrationOptions
            {
                DocumentSelector = Utils.YarnDocumentSelector,
                WorkDoneProgress = false,
            };
        }
    }
}
