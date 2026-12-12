using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YarnLanguageServer.Handlers
{
    internal class RenameHandler : IRenameHandler, IPrepareRenameHandler
    {
        private readonly Workspace workspace;

        public RenameHandler(Workspace workspace)
        {
            this.workspace = workspace;
        }

        public Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
        {
            var uri = request.TextDocument.Uri.ToUri();
            var project = workspace.GetProjectsForUri(uri).FirstOrDefault();
            var yarnFile = project?.GetFileData(uri);

            if (project == null || yarnFile == null)
            {
                return Task.FromResult<WorkspaceEdit?>(null);
            }

            (var tokenType, var token) = yarnFile.GetTokenAndType(request.Position);
            if (tokenType != YarnSymbolType.Unknown && token != null)
            {
                if (IsInvalidNewName(tokenType, request.NewName, out var message))
                {
                    workspace.ShowMessage($"{request.NewName} is not a valid name for a {tokenType}", MessageType.Error);
                    return Task.FromResult<WorkspaceEdit?>(null);
                }

                var referenceLocations = ReferencesHandler
                    .GetReferences(project, token.Text, tokenType);

                return Task.FromResult<WorkspaceEdit?>(GetRenameEdit(referenceLocations, request.NewName));
            }

            var enumSymbol = EnumSymbols.Find(project, yarnFile, request.Position);
            if (enumSymbol != null)
            {
                if (IsValidEnumName(request.NewName) == false)
                {
                    var kind = enumSymbol.IsCase ? "an enum case" : "an enum";
                    workspace.ShowMessage($"{request.NewName} is not a valid name for {kind}", MessageType.Error);
                    return Task.FromResult<WorkspaceEdit?>(null);
                }

                var referenceLocations = EnumSymbols.GetReferences(project, enumSymbol);

                return Task.FromResult<WorkspaceEdit?>(GetRenameEdit(referenceLocations, request.NewName));
            }

            return Task.FromResult<WorkspaceEdit?>(null);
        }

        private static WorkspaceEdit GetRenameEdit(IEnumerable<Location> locations, string newName)
        {
            var changes = locations.GroupBy(ls => ls.Uri).Select(locationsGroup =>
            {
                var edits = locationsGroup.Select(location => new TextEdit { Range = location.Range, NewText = newName });
                var tde = new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = locationsGroup.Key },
                    Edits = new TextEditContainer(edits),
                };
                return new WorkspaceEditDocumentChange(tde);
            });

            return new WorkspaceEdit
            {
                DocumentChanges = changes.ToArray(),
            };
        }

        /// <summary>
        /// Gets a value indicating whether a name can be used for an enum or
        /// an enum case: a letter or underscore, followed by letters, digits
        /// and underscores.
        /// </summary>
        private static bool IsValidEnumName(string name)
        {
            return name.Length > 0
                && (char.IsLetter(name[0]) || name[0] == '_')
                && name.All(c => char.IsLetterOrDigit(c) || c == '_');
        }

        public RenameRegistrationOptions GetRegistrationOptions(RenameCapability capability, ClientCapabilities clientCapabilities)
        {
            return new RenameRegistrationOptions
            {
                DocumentSelector = Utils.YarnDocumentSelector,
                PrepareProvider = true,
                WorkDoneProgress = false,
            };
        }

        public Task<RangeOrPlaceholderRange?> Handle(PrepareRenameParams request, CancellationToken cancellationToken)
        {
            var uri = request.TextDocument.Uri.ToUri();
            var project = workspace.GetProjectsForUri(uri).FirstOrDefault();
            var yarnFile = project?.GetFileData(uri);

            if (project == null || yarnFile == null)
            {
                return Task.FromResult<RangeOrPlaceholderRange?>(null);
            }

            (var tokenType, var token) = yarnFile.GetTokenAndType(request.Position);
            if (tokenType != YarnSymbolType.Unknown && token != null)
            {
                var range = PositionHelper.GetRange(yarnFile.LineStarts, token);
                return Task.FromResult<RangeOrPlaceholderRange?>(new RangeOrPlaceholderRange(range));
            }

            var enumSymbol = EnumSymbols.Find(project, yarnFile, request.Position);
            if (enumSymbol != null)
            {
                var range = PositionHelper.GetRange(yarnFile.LineStarts, enumSymbol.Token);
                return Task.FromResult<RangeOrPlaceholderRange?>(new RangeOrPlaceholderRange(range));
            }

            return Task.FromResult<RangeOrPlaceholderRange?>(null);
        }

        private static bool IsInvalidNewName(YarnSymbolType symbolType, string newName, out string message)
        {
            if (symbolType == YarnSymbolType.Variable && !newName.StartsWith('$'))
            {
                message = "Variable names must start with $ character";
                return true;
            }

            if ((symbolType == YarnSymbolType.Variable && newName.LastIndexOf('$') != 0)
             || (symbolType != YarnSymbolType.Variable && newName.Contains('$')))
            {
                message = "Invalid character $ found.";
                return true;
            }

            if (newName.Contains(' '))
            {
                message = "Spaces are not valid characters here.";
                return true;
            }

            message = string.Empty;
            return false;
        }
    }
}
