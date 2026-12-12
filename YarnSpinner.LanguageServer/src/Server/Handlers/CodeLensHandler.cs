using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YarnLanguageServer.Handlers
{
    internal class CodeLensHandler : ICodeLensHandler
    {
        private readonly Workspace workspace;

        public CodeLensHandler(Workspace workspace)
        {
            this.workspace = workspace;
        }

        public Task<CodeLensContainer> Handle(CodeLensParams request, CancellationToken cancellationToken)
        {
            var documentUri = request.TextDocument.Uri.ToUri();

            Project? project = workspace.GetProjectsForUri(documentUri).FirstOrDefault();
            YarnFileData? yarnFile = project?.GetFileData(documentUri);

            if (project == null || yarnFile == null)
            {
                return Task.FromResult(new CodeLensContainer());
            }

            var results = yarnFile.NodeInfos.SelectMany(nodeInfo =>
               {
                   var titleToken = nodeInfo.TitleToken;

                   if (titleToken == null || titleToken.StartIndex == -1)
                   {
                       // This is an error token - the node doesn't actually
                       // have a valid title. Return an empty collection of code
                       // lenses.
                       return Enumerable.Empty<CodeLens>();
                   }

                   var referenceLocations = ReferencesHandler.GetReferences(project, titleToken.Text, YarnSymbolType.Node);

                   // The jumps and detours to this node. The nodes of a node
                   // group share a title, so the titles are not counted.
                   var jumpLocations = project.Files
                       .SelectMany(file => file.NodeJumps
                           .Where(jump => jump.DestinationToken.Text == titleToken.Text)
                           .Select(jump => new Location
                           {
                               Uri = file.Uri,
                               Range = PositionHelper.GetRange(file.LineStarts, jump.DestinationToken),
                           }))
                       .ToList();
                   var count = jumpLocations.Count;

                   // OmniSharp Locations, Ranges and Positions have
                   // PascalCase property names, but the LSP wants
                   // camelCase. Provide our own serialization here to
                   // ensure this.
                   var serializer = new Newtonsoft.Json.JsonSerializer
                   {
                       ContractResolver = new CamelCasePropertyNamesContractResolver(),
                   };

                   var titlePosition = JToken.FromObject(PositionHelper.GetPosition(yarnFile.LineStarts, titleToken.StartIndex), serializer);
                   var referencesTitle = count == 1 ? "1 reference" : $"{count} references";

                   List<CodeLens> lenses = new();

                   if (workspace.ClientProvidesYarnCommands)
                   {
                       lenses.Add(new CodeLens
                       {
                           Range = PositionHelper.GetRange(yarnFile.LineStarts, titleToken),
                           Command = new Command
                           {
                               Title = referencesTitle,
                               Name = Commands.ShowReferences,
                               Arguments = new JArray
                               {
                                    titlePosition,
                                    JToken.FromObject(referenceLocations, serializer),
                               },
                           },
                       });
                       lenses.Add(new CodeLens
                       {
                           Range = PositionHelper.GetRange(yarnFile.LineStarts, titleToken),
                           Command = new Command
                           {
                               Title = "Show in Graph View",
                               Name = Commands.ShowNodeInGraphView,
                               Arguments = new JArray
                               {
                                    yarnFile.Uri,
                                    titleToken.Text,
                               },
                           },
                       });
                   }
                   else
                   {
                       // Other clients do not have the commands above. The
                       // references are given with the command that editors
                       // use for a list of locations. The graph view exists
                       // only in the extension for Visual Studio Code, so
                       // there is no lens for it.
                       lenses.Add(new CodeLens
                       {
                           Range = PositionHelper.GetRange(yarnFile.LineStarts, titleToken),
                           Command = new Command
                           {
                               Title = referencesTitle,
                               Name = Commands.ShowLocationsInEditor,
                               Arguments = new JArray
                               {
                                    yarnFile.Uri.ToString(),
                                    titlePosition,
                                    JToken.FromObject(jumpLocations, serializer),
                               },
                           },
                       });
                   }

                   if (nodeInfo.NodeGroupComplexity >= 0)
                   {
                       lenses.Add(new CodeLens
                       {
                           Range = PositionHelper.GetRange(yarnFile.LineStarts, titleToken),
                           Command = new Command
                           {
                               Name = string.Empty,
                               Title = $"Complexity: {nodeInfo.NodeGroupComplexity}",
                           },
                       });
                   }

                   return lenses;
               });

            CodeLensContainer result = new CodeLensContainer(results);
            return Task.FromResult(result);
        }

        public CodeLensRegistrationOptions GetRegistrationOptions(CodeLensCapability capability, ClientCapabilities clientCapabilities)
        {
            return new CodeLensRegistrationOptions
            {
                DocumentSelector = Utils.YarnDocumentSelector,
                ResolveProvider = false,
                WorkDoneProgress = false,
            };
        }
    }
}
