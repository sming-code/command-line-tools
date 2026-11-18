// using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;
using Tag.CommandLineTools.BuildPipelines.DomainContainerApp;

// MSBuildLocator.RegisterDefaults();

var contentFilesDirectoryParentCandidate = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
while (
    contentFilesDirectoryParentCandidate.EnumerateDirectories().All(directory => directory.Name != "contentFiles")
    && contentFilesDirectoryParentCandidate.Parent is not null)
{
    contentFilesDirectoryParentCandidate = contentFilesDirectoryParentCandidate.Parent;
}
var templateFolderPath = Path.Join(contentFilesDirectoryParentCandidate.FullName, "contentFiles", "template-files");
var targetSolutionFolder = new DirectoryInfo(args[0]);

while (
    targetSolutionFolder.EnumerateDirectories().All(directory => directory.Name != ".sming")
    && targetSolutionFolder.Parent is not null)
{
    targetSolutionFolder = targetSolutionFolder.Parent;
}

if (targetSolutionFolder.EnumerateDirectories().All(directory => directory.Name != ".sming"))
{
    throw new Exception("You must initialize a .sming folder in the root folder of your solution directory by using the smingInit command.");
}

var smingFolder = targetSolutionFolder
    .GetDirectories(".sming")
    .First();
var deploymentDefinition =
    File.ReadAllLines(
        smingFolder
            .GetFiles("deploy.def")
            .First()
            .FullName
    );
var solutionName = deploymentDefinition.GetNamedRowValue("solution-name");
var projectNameRoot = deploymentDefinition.GetNamedRowValue("project-name-root");
var dependenciesProjectName = deploymentDefinition.GetNamedRowValue("dependencies-project");
var dependenciesProjectPath = Path.Join(
    targetSolutionFolder.FullName,
    $"{projectNameRoot}.{dependenciesProjectName}",
    $"{projectNameRoot}.{dependenciesProjectName}.csproj"
);
using var workspace = MSBuildWorkspace.Create();
var solution = await workspace.OpenSolutionAsync(Path.Join(targetSolutionFolder.FullName, solutionName));
var solutionProjects = solution.Projects.ToList();

var sendEventMethods = solutionProjects
    .SelectMany(project => project.GetCompilationAsync().Result?.GetTypeByMetadataName("SmingCode.Utilities.Kafka.Producers.IKafkaProducer")?.GetMembers("SendEvent") ?? [])
    .ToList();
var mapConsumeMethods = solutionProjects
    .SelectMany(project => SymbolFinder.FindDeclarationsAsync(project, "MapConsumer", false).Result)
    .ToList();
var addApiMethods = solutionProjects
    .SelectMany(project => SymbolFinder.FindDeclarationsAsync(project, "AddApiClient", false).Result)
    .ToList();

DependencyDetail[] dependencyDetails = [
    .. addApiMethods.GetDependencyDetails(
        solution,
        arguments => new (
            arguments[1].AsString(),
            $"Branch to target for {arguments[0].AsString()} api client",
            string.Empty
        )
    ),
    .. sendEventMethods.GetDependencyDetails(
        solution,
        arguments => new (
            arguments[0].AsString(),
            $"Branch to target when sending to {arguments[0].AsString()} topic",
            $"send"
        )
    ),
    .. mapConsumeMethods.GetDependencyDetails(
        solution,
        arguments => new (
            arguments[0].AsString(),
            $"Branch to target when consuming from {arguments[0].AsString()} topic",
            $"consume"
        )
    )
];

var localDeployFolder = new DirectoryInfo(templateFolderPath);
var targetDeployFolder = targetSolutionFolder.CreateSubdirectory(".github.draft");

string[] addedFiles = [];

var appName = deploymentDefinition.GetNamedRowValue("app-name");
var logicalArea = deploymentDefinition.GetNamedRowValue("logical-area");
var serviceTypes = deploymentDefinition.GetNamedRowValue("service-types");
var appFriendlyName = deploymentDefinition.GetNamedRowValue("friendly-name");
var githubOrgName = deploymentDefinition.GetNamedRowValue("github-org-name");
var githubSourceName = deploymentDefinition.GetNamedRowValue("github-source-name");
var utilityPackageRoot = deploymentDefinition.GetNamedRowValue("utility-package-root");
string[] filesToIgnore = [];

int noInstancesLineIndex;
var overrides = smingFolder
    ?.GetFiles("*.depover")
    .Select(depOverFile => File.ReadAllLines(depOverFile.FullName))
    .Select(depOverLines => new
    {
        FileName = depOverLines.First()[7..],
        TextToReplace = depOverLines[
            (Array.FindIndex(depOverLines, line => line.StartsWith("£override")) + 1)
            ..
            Array.FindIndex(depOverLines, line => line.StartsWith("£with"))
        ].Select(line => line
            .Replace("£friendly-name", appFriendlyName)
            .Replace("£service-types", serviceTypes)
            .Replace("£project-name-root", projectNameRoot)
            .Replace("£app-name", appName)
            .Replace("£logical-area", logicalArea)
            .Replace("£github-org-name", githubOrgName)
            .Replace("£github-source-name", githubSourceName)
            .Replace("£utility-package-root", utilityPackageRoot)
        )
        .ToArray(),
        ReplacementText = depOverLines[
            (Array.FindIndex(depOverLines, line => line.StartsWith("£with")) + 1)
            ..
            Array.FindIndex(depOverLines, line => line.StartsWith("£end"))
        ].Select(line => line
            .Replace("£friendly-name", appFriendlyName)
            .Replace("£service-types", serviceTypes)
            .Replace("£project-name-root", projectNameRoot)
            .Replace("£app-name", appName)
            .Replace("£logical-area", logicalArea)
            .Replace("£github-org-name", githubOrgName)
            .Replace("£github-source-name", githubSourceName)
            .Replace("£utility-package-root", utilityPackageRoot)
        )
        .ToArray(),
        NoInstancesExpected = (noInstancesLineIndex = Array.FindIndex(depOverLines, line => line.StartsWith("£noInstancesExpected"))) == -1
            ? 1
            : int.Parse(depOverLines[noInstancesLineIndex][22..])
    })
    .ToList();

DirectoryInfo[] foldersToProcess = [
    localDeployFolder,
    .. localDeployFolder.GetDirectories("*", SearchOption.AllDirectories)
];

foreach(var localFolder in foldersToProcess)
{
    var targetFolder = localFolder.FullName.Replace(localDeployFolder.FullName, targetDeployFolder.FullName);
    Directory.CreateDirectory(targetFolder);
    var filesToProcess = localFolder.GetFiles()
        .Where(file => !filesToIgnore.Contains(file.Name));

    foreach (var localDeployFile in filesToProcess)
    {
        var targetFileName = localDeployFile.FullName.Replace(localDeployFolder.FullName, targetDeployFolder.FullName);

        var fileText = File.ReadAllLines(localDeployFile.FullName);

        var newFileLines = fileText
            .Select(line => line
                .Replace("£friendly-name", appFriendlyName)
                .Replace("£service-types", serviceTypes)
                .Replace("£project-name-root", projectNameRoot)
                .Replace("£app-name", appName)
                .Replace("£logical-area", logicalArea)
                .Replace("£github-org-name", githubOrgName)
                .Replace("£github-source-name", githubSourceName)
                .Replace("£utility-package-root", utilityPackageRoot)
            )
            .ToArray();

        int dependencyStartPoint;
        while ((dependencyStartPoint = Array.FindIndex(newFileLines, line => line.Contains("£dependencies"))) != -1)
        {
            var dependencyEndPoint = Array.FindIndex(newFileLines, dependencyStartPoint, line => line.Contains("dependencies£"));
            if (dependencyEndPoint is -1)
            {
                throw new Exception("Unmatched £dependencies has no related dependencies£");
            }
            var linesToRepeat = newFileLines[(dependencyStartPoint + 1)..dependencyEndPoint];

            var parsed = dependencyDetails
                .SelectMany(dependency => linesToRepeat
                    .Select(lineToRepeat =>
                        lineToRepeat.ParseDependencies(dependency)));

            newFileLines = [
                .. newFileLines[0..dependencyStartPoint],
                .. parsed,
                .. newFileLines[(dependencyEndPoint + 1)..]
            ];
        }

        int stagesStartPoint;
        while ((stagesStartPoint = Array.FindIndex(newFileLines, line => line.Contains("£stages"))) is not -1)
        {
            var stagesEndPoint = Array.FindIndex(newFileLines, stagesStartPoint, line => line.Contains("stages£"));
            if (stagesEndPoint is -1)
            {
                throw new Exception("Unmatched £stages has no related stages£");
            }
            var linesToRepeat = newFileLines
                .Skip(stagesStartPoint + 1)
                .TakeWhile(line => !line.Contains("stages£"))
                .ToList();

            var stageNames = newFileLines[stagesStartPoint].Trim()
                .Replace("£stages:", string.Empty)
                .Split(',')
                .Select(stageName => stageName.Trim())
                .ToList();

            var parsed = stageNames
                .Select(stage => new
                {
                    stage,
                    variables = newFileLines.Skip(stagesStartPoint + 1)
                        .TakeWhile(line => line.Contains("£stageVariable"))
                        .Select(line => line.Trim()
                            .Replace("£stageVariable(", string.Empty)
                            .TrimEnd(')')
                        )
                        .ToDictionary(
                            line => line.Split(',')[0],
                            line => string.Join(',', line.Split(',')[1..])
                                .Trim()
                                .ParseStages(stage, [])
                        )
                })
                .SelectMany(stageConfig => linesToRepeat
                    .Select(lineToRepeat => lineToRepeat.ParseStages(stageConfig.stage, stageConfig.variables))
                );

            newFileLines = [
                .. newFileLines[0..stagesStartPoint],
                .. parsed,
                .. newFileLines[(stagesEndPoint + 1)..]
            ];
        }

        int serviceTypesStartPoint;
        while ((serviceTypesStartPoint = Array.FindIndex(newFileLines, line => line.Contains("£serviceTypes"))) is not -1)
        {
            var serviceTypesEndPoint = Array.FindIndex(newFileLines, serviceTypesStartPoint, line => line.Contains("serviceTypes£"));
            if (serviceTypesEndPoint is -1)
            {
                throw new Exception("Unmatched £serviceTypes has no related serviceTypes£");
            }
            var linesToRepeat = newFileLines
                .Skip(serviceTypesStartPoint + 1)
                .TakeWhile(line => !line.Contains("serviceTypes£"))
                .ToList();

            var serviceTypesList = serviceTypes
                .Split(',')
                .Select(serviceType => serviceType.Trim())
                .ToList();

            var parsed = serviceTypesList
                .Select(serviceType => new
                {
                    serviceType,
                    variables = newFileLines.Skip(serviceTypesStartPoint + 1)
                        .TakeWhile(line => line.Contains("£serviceTypeVariable"))
                        .Select(line => line.Trim()
                            .Replace("£serviceTypeVariable(", string.Empty)
                            .TrimEnd(')')
                        )
                        .ToDictionary(
                            line => line.Split(',')[0],
                            line => string.Join(',', line.Split(',')[1..])
                                .Trim()
                                .ParseServiceTypes(serviceType, [])
                        )
                })
                .SelectMany(serviceTypeConfig => linesToRepeat
                    .Select(lineToRepeat => lineToRepeat.ParseServiceTypes(serviceTypeConfig.serviceType, serviceTypeConfig.variables))
                );

            newFileLines = [
                .. newFileLines[0..serviceTypesStartPoint],
                .. parsed,
                .. newFileLines[(serviceTypesEndPoint + 1)..]
            ];
        }

        var blankLineCounter = 0;
        var newFileLinesToWrite = newFileLines
            .Where(newFileLine => (blankLineCounter = string.IsNullOrWhiteSpace(newFileLine) ? blankLineCounter + 1 : 0) < 2)
            .ToArray();

        overrides?.Where(ovrd => ovrd.FileName == localDeployFile.Name)
            .ToList()
            .ForEach(ovrd =>
            {
                var noLinesInOverride = ovrd.TextToReplace.Length;
                var noInstancesFound = 0;

                for (int i = 0; i < newFileLinesToWrite.Length - noLinesInOverride; i++)
                {
                    if (Enumerable.Range(0, ovrd.TextToReplace.Length)
                        .All(index => ovrd.TextToReplace[index] == newFileLinesToWrite[i + index])
                    )
                    {
                        newFileLinesToWrite = [
                            .. newFileLinesToWrite[..i],
                            .. ovrd.ReplacementText,
                            .. newFileLinesToWrite[(i + ovrd.TextToReplace.Length)..]
                        ];

                        noInstancesFound++;
                        i += ovrd.ReplacementText.Length - 1;
                    }
                }

                if (noInstancesFound != ovrd.NoInstancesExpected)
                {
                    throw new Exception($"Found {noInstancesFound} instances of text to replace when {ovrd.NoInstancesExpected} expected.");
                }
            });

        File.WriteAllLines(targetFileName, newFileLinesToWrite);
        addedFiles = [..addedFiles, localDeployFile.Name];
    }
}

smingFolder?.GetFiles("*.depadd")
    ?.Select(depToAdd => File.ReadAllLines(depToAdd.FullName).First().Replace("£file: ", string.Empty))
    .ToList()
    .ForEach(fileToAdd =>
        File.Copy(
            Path.Join(targetSolutionFolder.FullName, ".deploy", fileToAdd),
            Path.Join(targetDeployFolder.FullName, fileToAdd)
        )
    );
