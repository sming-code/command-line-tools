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

foreach (
    var projectFile in currentDirectory.GetFiles(
        "*.csproj",
        SearchOption.AllDirectories
    )
)
{
    var fileTextLines = File.ReadAllLines(projectFile.FullName);
    (
        int startLine,
        int endLine,
        bool isProjectRefGroup,
        bool isPackageRefGroup,
        bool isInternalsVisibleGroup,
        bool isContentIncludeGroup,
        bool isUsingGroup,
        bool isFrameworkReferenceGroup,
        bool isPropertyGroup
    )[] itemGroups = [];

    int currentLineNo = 0;
    while ((currentLineNo = Array.FindIndex(
        fileTextLines,
        currentLineNo,
        line => line.Trim().Equals("<ItemGroup>", StringComparison.CurrentCultureIgnoreCase)
            || line.Trim().Equals("<PropertyGroup>", StringComparison.CurrentCultureIgnoreCase)
    )) != -1)
    {
        var itemGroupEndLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Trim().Equals("</ItemGroup>", StringComparison.CurrentCultureIgnoreCase)
                || line.Trim().Equals("</PropertyGroup>", StringComparison.CurrentCultureIgnoreCase)
        );

        if (itemGroupEndLine == -1)
        {
            throw new Exception("There's an item group that has no completion </ItemGroup>. Please fix before continuing.");
        }

        var nextProjectReferenceLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("<ProjectReference", StringComparison.CurrentCultureIgnoreCase)
        );
        var nextPackageReferenceLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("<PackageReference", StringComparison.CurrentCultureIgnoreCase)
        );
        var nextInternalsVisibleLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("InternalsVisibleToAttribute", StringComparison.CurrentCultureIgnoreCase)
        );
        var nextContentIncludeLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("<Content Include", StringComparison.CurrentCultureIgnoreCase)
        );
        var nextUsingLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("<Using Include", StringComparison.CurrentCultureIgnoreCase)
        );
        var nextFrameworkLine = Array.FindIndex(
            fileTextLines,
            currentLineNo,
            line => line.Contains("<FrameworkReference", StringComparison.CurrentCultureIgnoreCase)
        );
        var isPropertyGroup = fileTextLines[currentLineNo].Contains("<PropertyGroup>", StringComparison.CurrentCultureIgnoreCase);

        itemGroups = [
            ..itemGroups,
            (
                currentLineNo,
                itemGroupEndLine,
                nextProjectReferenceLine > -1 && nextProjectReferenceLine < itemGroupEndLine,
                nextPackageReferenceLine > -1 && nextPackageReferenceLine < itemGroupEndLine,
                nextInternalsVisibleLine > -1 && nextInternalsVisibleLine < itemGroupEndLine,
                nextContentIncludeLine > -1 && nextContentIncludeLine < itemGroupEndLine,
                nextUsingLine > -1 && nextUsingLine < itemGroupEndLine,
                nextFrameworkLine > -1 && nextFrameworkLine < itemGroupEndLine,
                isPropertyGroup
            )
        ];

        currentLineNo = itemGroupEndLine;
    }

    string[] getCombinedItemGroup(
        Func<(
            int startLine,
            int endLine,
            bool isProjectRefGroup,
            bool isPackageRefGroup,
            bool isInternalsVisibleGroup,
            bool isContentIncludeGroup,
            bool isUsingGroup,
            bool isFrameworkReferenceGroup,
            bool isPropertyGroup
        ), bool> predicate)
    {
        var noMatchedItemGroups = itemGroups.Count(predicate);
        var hasMatchedItemGroup = noMatchedItemGroups > 0;

        if (!hasMatchedItemGroup)
        {
            return [];
        }
        var (matchedItemGroupStartLine, matchedItemGroupEndLine, _, _, _, _, _, _, _)
            = itemGroups.FirstOrDefault(predicate);

        return noMatchedItemGroups == 1
            ? fileTextLines[matchedItemGroupStartLine..(matchedItemGroupEndLine + 1)]
            : [
                fileTextLines[matchedItemGroupStartLine],
                .. itemGroups.Where(predicate)
                    .SelectMany(itemGroup => fileTextLines.Skip(itemGroup.startLine + 1).Take(itemGroup.endLine - itemGroup.startLine - 1)),
                fileTextLines[matchedItemGroupEndLine]
            ];
    };

    var packageItemGroup = getCombinedItemGroup(ig => ig.isPackageRefGroup);
    var projectItemGroup = getCombinedItemGroup(ig => ig.isProjectRefGroup);
    var internalsItemGroup = getCombinedItemGroup(ig => ig.isInternalsVisibleGroup);
    var contentItemGroup = getCombinedItemGroup(ig => ig.isContentIncludeGroup);
    var usingItemGroup = getCombinedItemGroup(ig => ig.isUsingGroup);
    var frameworkReferenceItemGroup = getCombinedItemGroup(ig => ig.isFrameworkReferenceGroup);
    var propertyItemGroup = getCombinedItemGroup(ig => ig.isPropertyGroup);

    fileTextLines = [
        .. fileTextLines[..itemGroups.Min(ig => ig.startLine)],
        .. propertyItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. propertyItemGroup,
                string.Empty,
            ],
        .. frameworkReferenceItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. frameworkReferenceItemGroup,
                string.Empty,
            ],
        .. packageItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. packageItemGroup,
                string.Empty,
            ],
        .. projectItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. projectItemGroup,
                string.Empty,
            ],
        .. contentItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. contentItemGroup,
                string.Empty,
            ],
        .. usingItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. usingItemGroup,
                string.Empty,
            ],
        .. internalsItemGroup.Length == 0
            ? Array.Empty<string>()
            : [
                .. internalsItemGroup,
                string.Empty,
            ],
        .. fileTextLines[(itemGroups.Max(ig => ig.endLine) + 2)..]
    ];
    
    File.WriteAllLines(projectFile.FullName, fileTextLines);
}