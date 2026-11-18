// See https://aka.ms/new-console-template for more information
var currentDirectory = new DirectoryInfo(Environment.CurrentDirectory);
var utilityPackageVersionNumber = args[0];

while (
    currentDirectory.EnumerateDirectories().All(directory => directory.Name != ".sming")
    && currentDirectory.Parent is not null)
{
    currentDirectory = currentDirectory.Parent;
}

if (currentDirectory.EnumerateDirectories().All(directory => directory.Name != ".sming"))
{
    throw new Exception("You must initialize a .sming folder in the root folder of your solution directory by using the smingInit command.");
}

var settingsFile = currentDirectory.GetDirectories(".sming").First().GetFiles("root-utilities-project.smingconfig").FirstOrDefault()
    ?? throw new Exception(
        "You must have a root-utilities-project.smingconfig file in your .sming folder containing the root project name to look for when re-pointing."
    );
var rootUtilitiesProjectName = File.ReadAllText(settingsFile.FullName).Trim();

foreach (
    var projectFile in currentDirectory.GetFiles(
        "*.csproj",
        SearchOption.AllDirectories
    )
    .Where(file =>
        !file.Name.Contains(rootUtilitiesProjectName)
    ))
{
    var fileTextLines = File.ReadAllLines(projectFile.FullName);
    (int startLine, int endLine, bool isProjectRefGroup, bool isPackageRefGroup)[] itemGroups = [];

    var firstTagUtilityProjectReferenceIndex = Array.FindIndex(
        fileTextLines,
        line => line.Contains("<ProjectReference", StringComparison.CurrentCultureIgnoreCase)
            && line.Contains($"{rootUtilitiesProjectName}.", StringComparison.CurrentCultureIgnoreCase)
    );

    if (firstTagUtilityProjectReferenceIndex == -1)
    {
        continue;
    }

    int projectReferenceItemGroupStart = Enumerable.Range(0, firstTagUtilityProjectReferenceIndex)
        .Reverse()
        .First(lineNo => fileTextLines[lineNo].Trim().StartsWith("<ItemGroup>"));
    int tagUtilityProjectReferenceIndex;
    string[] allTagUtilityPackageReferences = [];
    while ((tagUtilityProjectReferenceIndex = Array.FindIndex(
        fileTextLines,
        line => line.Contains("<ProjectReference", StringComparison.CurrentCultureIgnoreCase)
            && line.Contains($"{rootUtilitiesProjectName}.", StringComparison.CurrentCultureIgnoreCase)
    )) != -1)
    {
        var utilityProjectReference = fileTextLines[tagUtilityProjectReferenceIndex];
        int tagCodeUtilityNameStartIndex;

        allTagUtilityPackageReferences = [
            .. allTagUtilityPackageReferences,
            new string([
                .. utilityProjectReference.TakeWhile(char.IsWhiteSpace),
                .. "<PackageReference Include=\"",
                .. utilityProjectReference.AsSpan()[
                    (tagCodeUtilityNameStartIndex = utilityProjectReference.IndexOf($"{rootUtilitiesProjectName}"))
                    ..
                    utilityProjectReference.IndexOf('\\', tagCodeUtilityNameStartIndex)
                ],
                .. $"\" Version=\"{utilityPackageVersionNumber}\" />"
            ])
        ];

        fileTextLines = [
            .. fileTextLines[..tagUtilityProjectReferenceIndex],
            .. fileTextLines[(tagUtilityProjectReferenceIndex + 1)..]
        ];
    }

    var projectReferenceItemGroupEnd = Array.FindIndex(
        fileTextLines,
        projectReferenceItemGroupStart,
        line => line.Trim().StartsWith("</ItemGroup>")
    );
    var projectReferenceItemGroupEmptied = projectReferenceItemGroupEnd == projectReferenceItemGroupStart + 1;
    var hasPackageReferences = fileTextLines.Any(line => line.Contains("<PackageReference", StringComparison.CurrentCultureIgnoreCase));

    // With nowhere else to put the package references, the emptied group is reused rather than removed
    if (projectReferenceItemGroupEmptied && !hasPackageReferences)
    {
        fileTextLines = [
            .. fileTextLines[..projectReferenceItemGroupEnd],
            .. allTagUtilityPackageReferences,
            .. fileTextLines[projectReferenceItemGroupEnd..]
        ];
    }
    else
    {
        var itemGroupOpeningLine = fileTextLines[projectReferenceItemGroupStart];

        if (projectReferenceItemGroupEmptied)
        {
            fileTextLines = [
                .. fileTextLines[..projectReferenceItemGroupStart],
                .. fileTextLines[(projectReferenceItemGroupStart + 3)..]
            ];
        }

        var firstPackageReferenceIndex = Array.FindIndex(
            fileTextLines,
            line => line.Contains("<PackageReference", StringComparison.CurrentCultureIgnoreCase)
        );
        int packageReferenceItemGroupEnd;
        fileTextLines = firstPackageReferenceIndex != -1
            ? [
                .. fileTextLines[..(packageReferenceItemGroupEnd = Array.FindIndex(
                    fileTextLines,
                    firstPackageReferenceIndex,
                    line => line.Trim().StartsWith("</ItemGroup>")
                ))],
                .. allTagUtilityPackageReferences,
                .. fileTextLines[packageReferenceItemGroupEnd..]
            ]
            : [
                .. fileTextLines[..projectReferenceItemGroupStart],
                itemGroupOpeningLine,
                .. allTagUtilityPackageReferences,
                itemGroupOpeningLine.Replace("<", "</"),
                "",
                .. fileTextLines[projectReferenceItemGroupStart..]
            ];
    }

    File.WriteAllLines(projectFile.FullName, fileTextLines);
}