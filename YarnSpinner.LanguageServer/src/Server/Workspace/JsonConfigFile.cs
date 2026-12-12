using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using Position = OmniSharp.Extensions.LanguageServer.Protocol.Models.Position;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace YarnLanguageServer
{
    internal class JsonConfigFile : IActionSource
    {
        private readonly List<Action> actions = new List<Action>();

        /// <summary>
        /// Initializes a new instance of the <see cref="JsonConfigFile"/>
        /// class.
        /// </summary>
        /// <param name="text">The JSON text of the file.</param>
        /// <param name="isBuiltIn">Whether the actions in the file are part
        /// of Yarn Spinner itself.</param>
        /// <param name="sourceUri">The location of the file. If it is given,
        /// an action that does not say where it is defined is treated as
        /// defined by its entry in this file.</param>
        public JsonConfigFile(string text, bool isBuiltIn, Uri? sourceUri = null)
        {
            var parsedConfig = JsonConvert.DeserializeObject<JsonConfigFormat>(text);

            var nameRanges = sourceUri != null
                ? GetNameRanges(text)
                : new Dictionary<(ActionType, int), Range>();

            void AddActions(List<RegisteredDefinition> definitions, ActionType type)
            {
                for (int i = 0; i < definitions.Count; i++)
                {
                    Action action = definitions[i].ToAction();
                    action.IsBuiltIn = isBuiltIn;
                    action.Type = type;

                    if ((action.SourceFileUri == null || action.SourceRange == null)
                        && nameRanges.TryGetValue((type, i), out var nameRange))
                    {
                        action.SourceFileUri = sourceUri;
                        action.SourceRange = nameRange;
                    }

                    actions.Add(action);
                }
            }

            AddActions(parsedConfig.Functions, ActionType.Function);
            AddActions(parsedConfig.Commands, ActionType.Command);
        }

        /// <summary>
        /// Finds where the name of each action is written in the text of a
        /// definitions file.
        /// </summary>
        /// <param name="text">The JSON text of the file.</param>
        /// <returns>The range of the value of each <c>YarnName</c>
        /// property, without its quotes. The key is the type of the action
        /// and its index in the list that it is in.</returns>
        private static Dictionary<(ActionType Type, int Index), Range> GetNameRanges(string text)
        {
            var result = new Dictionary<(ActionType, int), Range>();

            JObject root;
            try
            {
                root = JObject.Parse(text, new JsonLoadSettings { LineInfoHandling = LineInfoHandling.Load });
            }
            catch (JsonException)
            {
                return result;
            }

            var lines = text.Split('\n');

            void AddRanges(string listName, ActionType type)
            {
                if (root.GetValue(listName, StringComparison.OrdinalIgnoreCase) is not JArray list)
                {
                    return;
                }

                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is not JObject entry
                        || entry.GetValue("YarnName", StringComparison.OrdinalIgnoreCase) is not JValue nameValue
                        || nameValue.Value is not string name
                        || nameValue is not IJsonLineInfo lineInfo
                        || lineInfo.HasLineInfo() == false)
                    {
                        continue;
                    }

                    // Line numbers start at 1. A string value is on a single
                    // line, and its line information is for the end of it.
                    var lineIndex = lineInfo.LineNumber - 1;
                    if (lineIndex < 0 || lineIndex >= lines.Length)
                    {
                        continue;
                    }

                    var quotedName = "\"" + name + "\"";
                    var searchEnd = Math.Min(lineInfo.LinePosition, lines[lineIndex].Length);
                    var column = lines[lineIndex].LastIndexOf(quotedName, Math.Max(searchEnd - 1, 0), StringComparison.Ordinal);
                    if (column < 0)
                    {
                        column = lines[lineIndex].IndexOf(quotedName, StringComparison.Ordinal);
                    }

                    if (column < 0)
                    {
                        continue;
                    }

                    result[(type, i)] = new Range(
                        new Position(lineIndex, column + 1),
                        new Position(lineIndex, column + 1 + name.Length));
                }
            }

            AddRanges(nameof(JsonConfigFormat.Functions), ActionType.Function);
            AddRanges(nameof(JsonConfigFormat.Commands), ActionType.Command);

            return result;
        }

        public IEnumerable<Action> GetActions()
        {
            return actions;
        }

        internal void MergeWith(JsonConfigFile newFile)
        {
            this.actions.AddRange(newFile.actions);
        }

        internal class JsonConfigFormat
        {
            public List<RegisteredDefinition> Functions { get; set; } = new();
            public List<RegisteredDefinition> Commands { get; set; } = new();
        }
    }
}
