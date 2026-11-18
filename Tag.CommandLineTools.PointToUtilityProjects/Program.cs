// See https://aka.ms/new-console-template for more information
var currentDirectory = new DirectoryInfo(Environment.CurrentDirectory);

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

// The folder holding the utility projects, such as a clone of the utilities repo. Defaults to the solution folder, for
// utilities copied in
var utilitiesDirectory = args.Length > 0
    ? new DirectoryInfo(Path.GetFullPath(args[0]))
    : currentDirectory;

if (!utilitiesDirectory.Exists)
{
    throw new Exception($"The utilities folder {utilitiesDirectory.FullName} doesn't exist.");
}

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

    var firstTagUtilityPackageReferenceIndex = Array.FindIndex(
        fileTextLines,
        line => line.Contains("<PackageReference", StringComparison.CurrentCultureIgnoreCase)
            && line.Contains($"{rootUtilitiesProjectName}.", StringComparison.CurrentCultureIgnoreCase)
    );

    if (firstTagUtilityPackageReferenceIndex == -1)
    {
        continue;
    }

    int packageReferenceItemGroupStart = Enumerable.Range(0, firstTagUtilityPackageReferenceIndex)
        .Reverse()
        .First(lineNo => fileTextLines[lineNo].Trim().StartsWith("<ItemGroup>"));
    int tagUtilityPackageReferenceIndex;
    string[] allTagUtilityProjectReferences = [];
    while ((tagUtilityPackageReferenceIndex = Array.FindIndex(
        fileTextLines,
        line => line.Contains("<PackageReference", StringComparison.CurrentCultureIgnoreCase)
            && line.Contains($"{rootUtilitiesProjectName}.", StringComparison.CurrentCultureIgnoreCase)
    )) != -1)
    {
        var utilityPackageReference = fileTextLines[tagUtilityPackageReferenceIndex];
        var utilityNameStartIndex = utilityPackageReference.IndexOf(rootUtilitiesProjectName);
        var utilityName = utilityPackageReference[utilityNameStartIndex..utilityPackageReference.IndexOf('"', utilityNameStartIndex)];
        var utilityProjectPath = Path.Combine(utilitiesDirectory.FullName, utilityName, $"{utilityName}.csproj");

        if (!File.Exists(utilityProjectPath))
        {
            Console.WriteLine($"Warning: {projectFile.Name} references {utilityName}, but {utilityProjectPath} doesn't exist.");
        }

        allTagUtilityProjectReferences = [
            .. allTagUtilityProjectReferences,
            new string([
                .. utilityPackageReference.TakeWhile(char.IsWhiteSpace),
                .. $"<ProjectReference Include=\"{Path.GetRelativePath(projectFile.DirectoryName!, utilityProjectPath).Replace('/', '\\')}\" />"
            ])
        ];

        fileTextLines = [
            .. fileTextLines[..tagUtilityPackageReferenceIndex],
            .. fileTextLines[(tagUtilityPackageReferenceIndex + 1)..]
        ];
    }

    var packageReferenceItemGroupEnd = Array.FindIndex(
        fileTextLines,
        packageReferenceItemGroupStart,
        line => line.Trim().StartsWith("</ItemGroup>")
    );
    var packageReferenceItemGroupEmptied = packageReferenceItemGroupEnd == packageReferenceItemGroupStart + 1;
    var hasProjectReferences = fileTextLines.Any(line => line.Contains("<ProjectReference", StringComparison.CurrentCultureIgnoreCase));

    // With nowhere else to put the project references, the emptied group is reused rather than removed
    if (packageReferenceItemGroupEmptied && !hasProjectReferences)
    {
        fileTextLines = [
            .. fileTextLines[..packageReferenceItemGroupEnd],
            .. allTagUtilityProjectReferences,
            .. fileTextLines[packageReferenceItemGroupEnd..]
        ];
    }
    else
    {
        var itemGroupOpeningLine = fileTextLines[packageReferenceItemGroupStart];

        if (packageReferenceItemGroupEmptied)
        {
            fileTextLines = [
                .. fileTextLines[..packageReferenceItemGroupStart],
                .. fileTextLines[(packageReferenceItemGroupStart + 3)..]
            ];
        }

        var firstProjectReferenceIndex = Array.FindIndex(
            fileTextLines,
            line => line.Contains("<ProjectReference", StringComparison.CurrentCultureIgnoreCase)
        );
        int projectReferenceItemGroupEnd;
        fileTextLines = firstProjectReferenceIndex != -1
            ? [
                .. fileTextLines[..(projectReferenceItemGroupEnd = Array.FindIndex(
                    fileTextLines,
                    firstProjectReferenceIndex,
                    line => line.Trim().StartsWith("</ItemGroup>")
                ))],
                .. allTagUtilityProjectReferences,
                .. fileTextLines[projectReferenceItemGroupEnd..]
            ]
            : [
                .. fileTextLines[..(packageReferenceItemGroupEnd + 2)],
                itemGroupOpeningLine,
                .. allTagUtilityProjectReferences,
                itemGroupOpeningLine.Replace("<", "</"),
                .. fileTextLines[(packageReferenceItemGroupEnd + 1)..]
            ];
    }

    File.WriteAllLines(projectFile.FullName, fileTextLines);
}