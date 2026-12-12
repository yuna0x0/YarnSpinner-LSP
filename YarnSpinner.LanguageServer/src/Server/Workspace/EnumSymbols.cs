using Antlr4.Runtime;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Generic;
using System.Linq;

namespace YarnLanguageServer
{
    /// <summary>
    /// The declaration of an enum in a Yarn file.
    /// </summary>
    /// <param name="NameToken">The token that has the name of the
    /// enum.</param>
    /// <param name="CaseTokens">The tokens that have the names of its
    /// cases.</param>
    internal record EnumDeclarationInfo(IToken NameToken, IReadOnlyList<IToken> CaseTokens);

    /// <summary>
    /// A use of an enum case in an expression, such as <c>Weather.Rain</c> or
    /// <c>.Rain</c>.
    /// </summary>
    /// <param name="TypeNameToken">The token that has the name of the enum,
    /// if it was written.</param>
    /// <param name="MemberNameToken">The token that has the name of the
    /// case.</param>
    internal record EnumMemberReference(IToken? TypeNameToken, IToken MemberNameToken);

    /// <summary>
    /// An enum, or a case of an enum, at a position in a file.
    /// </summary>
    /// <param name="Token">The token at the position.</param>
    /// <param name="EnumName">The name of the enum.</param>
    /// <param name="CaseName">The name of the case, or <see langword="null"/>
    /// if the symbol is the enum itself.</param>
    internal record EnumSymbol(IToken Token, string EnumName, string? CaseName)
    {
        public bool IsCase => CaseName != null;
    }

    /// <summary>
    /// Finds the enums of a project, and the places that use them.
    /// </summary>
    internal static class EnumSymbols
    {
        /// <summary>
        /// Gets the enum or enum case at a position in a file.
        /// </summary>
        /// <param name="project">The project that the file belongs to.</param>
        /// <param name="file">The file to look in.</param>
        /// <param name="position">The position to look at.</param>
        /// <returns>The symbol, or <see langword="null"/> if the position is
        /// not on the name of an enum or enum case that the project
        /// declares. A case that is written without the name of its enum is
        /// found only if a single enum declares it.</returns>
        public static EnumSymbol? Find(Project project, YarnFileData file, Position position)
        {
            bool IsAtPosition(IToken token) => PositionHelper.DoesPositionContainToken(position, token);

            EnumSymbol? candidate = null;

            foreach (var node in file.NodeInfos)
            {
                foreach (var declaration in node.EnumDeclarations)
                {
                    if (IsAtPosition(declaration.NameToken))
                    {
                        return new EnumSymbol(declaration.NameToken, declaration.NameToken.Text, null);
                    }

                    foreach (var caseToken in declaration.CaseTokens)
                    {
                        if (IsAtPosition(caseToken))
                        {
                            return new EnumSymbol(caseToken, declaration.NameToken.Text, caseToken.Text);
                        }
                    }
                }

                foreach (var reference in node.EnumMemberReferences)
                {
                    if (reference.TypeNameToken != null && IsAtPosition(reference.TypeNameToken))
                    {
                        candidate = new EnumSymbol(reference.TypeNameToken, reference.TypeNameToken.Text, null);
                    }
                    else if (IsAtPosition(reference.MemberNameToken))
                    {
                        var enumName = reference.TypeNameToken?.Text ?? GetOnlyEnumWithCase(project, reference.MemberNameToken.Text);
                        if (enumName == null)
                        {
                            return null;
                        }

                        candidate = new EnumSymbol(reference.MemberNameToken, enumName, reference.MemberNameToken.Text);
                    }
                }

                foreach (var typeToken in node.TypeReferences)
                {
                    if (IsAtPosition(typeToken))
                    {
                        candidate = new EnumSymbol(typeToken, typeToken.Text, null);
                    }
                }
            }

            if (candidate == null)
            {
                return null;
            }

            // The name may be that of a built-in type, or of something that
            // is not declared.
            var declarations = GetDeclarations(project).Where(d => d.Declaration.NameToken.Text == candidate.EnumName);
            if (candidate.IsCase)
            {
                declarations = declarations.Where(d => d.Declaration.CaseTokens.Any(c => c.Text == candidate.CaseName));
            }

            return declarations.Any() ? candidate : null;
        }

        /// <summary>
        /// Gets the places where an enum or enum case is declared.
        /// </summary>
        /// <param name="project">The project to look in.</param>
        /// <param name="symbol">The enum or enum case.</param>
        /// <returns>The locations of the declarations.</returns>
        public static IEnumerable<Location> GetDefinitions(Project project, EnumSymbol symbol)
        {
            foreach (var (file, declaration) in GetDeclarations(project))
            {
                if (declaration.NameToken.Text != symbol.EnumName)
                {
                    continue;
                }

                if (symbol.IsCase == false)
                {
                    yield return GetLocation(file, declaration.NameToken);
                    continue;
                }

                foreach (var caseToken in declaration.CaseTokens.Where(c => c.Text == symbol.CaseName))
                {
                    yield return GetLocation(file, caseToken);
                }
            }
        }

        /// <summary>
        /// Gets the places where an enum or enum case is declared or used.
        /// </summary>
        /// <param name="project">The project to look in.</param>
        /// <param name="symbol">The enum or enum case.</param>
        /// <returns>The locations, with the declarations first.</returns>
        public static IEnumerable<Location> GetReferences(Project project, EnumSymbol symbol)
        {
            foreach (var definition in GetDefinitions(project, symbol))
            {
                yield return definition;
            }

            // A case that is written without the name of its enum belongs to
            // this enum only if no other enum has a case of that name.
            var isCaseNameUnique = symbol.IsCase && GetOnlyEnumWithCase(project, symbol.CaseName!) == symbol.EnumName;

            foreach (var file in project.Files)
            {
                foreach (var node in file.NodeInfos)
                {
                    foreach (var reference in node.EnumMemberReferences)
                    {
                        if (symbol.IsCase == false)
                        {
                            if (reference.TypeNameToken?.Text == symbol.EnumName)
                            {
                                yield return GetLocation(file, reference.TypeNameToken);
                            }

                            continue;
                        }

                        if (reference.MemberNameToken.Text != symbol.CaseName)
                        {
                            continue;
                        }

                        if (reference.TypeNameToken != null ? reference.TypeNameToken.Text == symbol.EnumName : isCaseNameUnique)
                        {
                            yield return GetLocation(file, reference.MemberNameToken);
                        }
                    }

                    if (symbol.IsCase == false)
                    {
                        foreach (var typeToken in node.TypeReferences.Where(t => t.Text == symbol.EnumName))
                        {
                            yield return GetLocation(file, typeToken);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Gets the text to show when the pointer is over an enum or enum
        /// case.
        /// </summary>
        /// <param name="project">The project that declares the enum.</param>
        /// <param name="symbol">The enum or enum case.</param>
        /// <returns>Markdown text.</returns>
        public static string GetDescription(Project project, EnumSymbol symbol)
        {
            // The compiled type has the values and descriptions of the
            // cases. It is missing while the project does not compile.
            var type = project.Enums.FirstOrDefault(e => e.Name == symbol.EnumName);
            var cases = type?.EnumCases.ToDictionary(c => c.Key, c => c.Value);

            var builder = new System.Text.StringBuilder();

            if (symbol.IsCase)
            {
                builder.AppendLine($"Enum case: `{symbol.EnumName}.{symbol.CaseName}`");

                if (cases != null && cases.TryGetValue(symbol.CaseName!, out var enumCase))
                {
                    builder.AppendLine().AppendLine($"Value: `{FormatValue(enumCase.Value)}`");

                    if (string.IsNullOrWhiteSpace(enumCase.Description) == false)
                    {
                        builder.AppendLine().AppendLine(enumCase.Description);
                    }
                }

                return builder.ToString();
            }

            builder.AppendLine($"Enum: `{symbol.EnumName}`");

            if (type != null && string.IsNullOrWhiteSpace(type.Description) == false)
            {
                builder.AppendLine().AppendLine(type.Description);
            }

            var caseNames = GetDeclarations(project)
                .Where(d => d.Declaration.NameToken.Text == symbol.EnumName)
                .SelectMany(d => d.Declaration.CaseTokens)
                .Select(c => c.Text)
                .Distinct();

            builder.AppendLine().AppendLine("Cases:").AppendLine();

            foreach (var caseName in caseNames)
            {
                if (cases != null && cases.TryGetValue(caseName, out var enumCase))
                {
                    builder.AppendLine($"- `{caseName}` = `{FormatValue(enumCase.Value)}`");
                }
                else
                {
                    builder.AppendLine($"- `{caseName}`");
                }
            }

            return builder.ToString();
        }

        private static string FormatValue(System.IConvertible value)
        {
            return value is string text
                ? $"\"{text}\""
                : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static IEnumerable<(YarnFileData File, EnumDeclarationInfo Declaration)> GetDeclarations(Project project)
        {
            return project.Files.SelectMany(file => file.NodeInfos
                .SelectMany(node => node.EnumDeclarations)
                .Select(declaration => (file, declaration)));
        }

        private static string? GetOnlyEnumWithCase(Project project, string caseName)
        {
            var enumNames = GetDeclarations(project)
                .Where(d => d.Declaration.CaseTokens.Any(c => c.Text == caseName))
                .Select(d => d.Declaration.NameToken.Text)
                .Distinct()
                .ToList();

            return enumNames.Count == 1 ? enumNames[0] : null;
        }

        private static Location GetLocation(YarnFileData file, IToken token)
        {
            return new Location
            {
                Uri = file.Uri,
                Range = PositionHelper.GetRange(file.LineStarts, token),
            };
        }
    }
}
