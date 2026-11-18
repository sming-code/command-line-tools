using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;

namespace Tag.CommandLineTools.BuildPipelines.DomainContainerApp;

internal static class Helpers
{
    internal static InvocationExpressionSyntax TraverseToInvocationExpression(
        this SyntaxToken token
    )
    {
        var node = token.Parent!;

        while (!node.IsKind(SyntaxKind.InvocationExpression))
        {
            node = node.Parent!;
        }

        return (InvocationExpressionSyntax)node;
    }

    internal static string ParseDependencies(
        this string original,
        DependencyDetail dependencyDetail
    )
    {
        return original
            .Replace(
                "£dependencyPropertyHeading",
                dependencyDetail.PropertyHeading
            )
            .Replace(
                "£dependencyActionsParameterName",
                dependencyDetail.ActionsParameterName
            )
            .Replace(
                "£dependencyBicepParameterName",
                dependencyDetail.BicepParameterName
            );
    }

    internal static string ParseStages(
        this string original,
        string stageName,
        Dictionary<string, string> variables
    )
    {
        int ifIndex;
        while ((ifIndex = original.IndexOf("£stageIf")) is not -1)
        {
            var actualIfStartIndex = ifIndex + "£stageIf".Length;
            var ifEndIndex = original.IndexOf("stageIf£", actualIfStartIndex);
            if (ifEndIndex is -1)
            {
                throw new Exception("No matching stageIf£ found for opening £stageIf");
            }

            var stageOption = original[actualIfStartIndex..ifEndIndex].Split('~')
                .First(stage => stage.Split(';')[0] == stageName)
                .Split(';')[1];

            original = $"{original[..ifIndex]}{stageOption}{original[(ifEndIndex + "stageIf£".Length)..]}";
        }

        foreach (var kvp in variables)
        {
            original = original.Replace($"£{kvp.Key}", kvp.Value);
        }

        return original.Replace("£stageUpperName", stageName.ToUpper()).Replace("£stageLowerName", stageName.ToLower());
    }

    internal static string ParseServiceTypes(
        this string original,
        string serviceType,
        Dictionary<string, string> variables
    )
    {
        int ifIndex;
        while ((ifIndex = original.IndexOf("£serviceTypeIf")) is not -1)
        {
            var actualIfStartIndex = ifIndex + "£serviceTypeIf".Length;
            var ifEndIndex = original.IndexOf("serviceTypeIf£", actualIfStartIndex);
            if (ifEndIndex is -1)
            {
                throw new Exception("No matching serviceTypeIf£ found for opening £serviceTypeIf");
            }

            var serviceTypeOption = original[actualIfStartIndex..ifEndIndex].Split('~')
                .First(serviceType => serviceType.Split(';')[0] == serviceType)
                .Split(';')[1];

            original = $"{original[..ifIndex]}{serviceTypeOption}{original[(ifEndIndex + "serviceTypeIf£".Length)..]}";
        }

        foreach (var kvp in variables)
        {
            original = original.Replace($"£{kvp.Key}", kvp.Value);
        }

        return original
            .Replace("£serviceTypeUpperName", serviceType.ToUpper())
            .Replace("£serviceTypeLowerName", serviceType.ToLower())
            .Replace("£serviceTypePascalName", new string([ serviceType.ToUpper().First(), .. serviceType[1..].ToLower() ]));
    }

    internal static IEnumerable<DependencyDetail> GetDependencyDetails(
        this List<ISymbol> targetMethods,
        Solution solution,
        Func<ArgumentSyntax[], DependencyDetail> dependencyDetailBuilder
    ) => targetMethods.Count is 0
        ? []
        : targetMethods
            .SelectMany(targetMethod =>
                SymbolFinder.FindReferencesAsync(targetMethod, solution).Result
                    .SelectMany(instantiation => instantiation.Locations)
            )
            .Select(loc => loc.Location.SourceTree!.GetRoot().FindToken(loc.Location.SourceSpan.Start))
            .Select(token => token.TraverseToInvocationExpression().ArgumentList.Arguments.ToArray())
            .Select(dependencyDetailBuilder)
            .Distinct();

    internal static string GetNamedRowValue(
        this string[] allRows,
        string rowName
    ) => allRows
        .First(line => line.StartsWith($"£{rowName}: "))
        .Replace($"£{rowName}: ", string.Empty);

    internal static string AsString(
        this ArgumentSyntax argument
    ) => argument.ToString().Trim('"');
}

internal record DependencyDetail(
    string DependencyTarget,
    string PropertyHeading,
    string VariablePrefix
)
{
    internal string ActionsParameterName => string.IsNullOrEmpty(VariablePrefix)
        ? $"{DependencyTarget}-target-branch"
        : $"{VariablePrefix}-{DependencyTarget}-target-branch";
    internal string BicepParameterName => ActionsParameterName.Replace('-', '_');
};