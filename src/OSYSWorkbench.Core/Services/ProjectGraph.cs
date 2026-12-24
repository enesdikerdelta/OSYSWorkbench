using System.Xml.Linq;

namespace OSYSWorkbench.Core.Services;

public sealed class ProjectGraph
{
    public ProjectGraphSnapshot Build(string repository)
    {
        string root = Path.GetFullPath(repository);
        IReadOnlyList<string> projects = new ProjectCatalog()
            .Discover(root)
            .Select(project => project.Path)
            .ToArray();

        var assemblyOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new Dictionary<string, ProjectFile>(StringComparer.OrdinalIgnoreCase);

        foreach (string project in projects)
        {
            ProjectFile file = ReadProject(project);
            parsed[project] = file;
            if (!assemblyOwners.TryAdd(file.AssemblyName, project))
            {
                ambiguous.Add(file.AssemblyName);
            }
        }

        foreach (string name in ambiguous)
        {
            assemblyOwners.Remove(name);
        }

        var dependencies = projects.ToDictionary(
            project => project,
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        var dependents = projects.ToDictionary(
            project => project,
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        foreach (string project in projects)
        {
            ProjectFile file = parsed[project];
            foreach (string reference in file.ProjectReferences)
            {
                string resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project)!, reference));
                AddEdge(project, resolved, dependencies, dependents);
            }

            foreach (string hint in file.HintPaths)
            {
                string assembly = Path.GetFileNameWithoutExtension(hint);
                if (assemblyOwners.TryGetValue(assembly, out string? owner))
                {
                    AddEdge(project, owner, dependencies, dependents);
                }
            }
        }

        return new ProjectGraphSnapshot(projects, dependencies, dependents);
    }

    public IReadOnlyList<string> ExpandWithDependents(
        ProjectGraphSnapshot graph,
        IEnumerable<string> seeds)
    {
        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(seeds.Where(graph.Projects.Contains));
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            if (!affected.Add(current))
            {
                continue;
            }

            foreach (string dependent in graph.Dependents[current])
            {
                pending.Push(dependent);
            }
        }

        return Order(graph, affected);
    }

    public IReadOnlyList<string> Order(ProjectGraphSnapshot graph, IEnumerable<string> projects)
    {
        var remaining = projects.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ready = remaining
            .Where(project => graph.Dependencies[project].Count(remaining.Contains) == 0)
            .OrderBy(ProjectMatcher.BuildPriority)
            .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var ordered = new List<string>();

        while (ready.Count > 0)
        {
            string next = ready[0];
            ready.RemoveAt(0);
            if (!remaining.Remove(next))
            {
                continue;
            }

            ordered.Add(next);
            foreach (string dependent in graph.Dependents[next].Where(remaining.Contains))
            {
                if (graph.Dependencies[dependent].All(dependency => !remaining.Contains(dependency)))
                {
                    ready.Add(dependent);
                }
            }

            ready = ready
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ProjectMatcher.BuildPriority)
                .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        ordered.AddRange(remaining
            .OrderBy(ProjectMatcher.BuildPriority)
            .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase));
        return ordered;
    }

    private static void AddEdge(
        string project,
        string dependency,
        Dictionary<string, HashSet<string>> dependencies,
        Dictionary<string, HashSet<string>> dependents)
    {
        if (string.Equals(project, dependency, StringComparison.OrdinalIgnoreCase) ||
            !dependencies.ContainsKey(dependency))
        {
            return;
        }

        dependencies[project].Add(dependency);
        dependents[dependency].Add(project);
    }

    private static ProjectFile ReadProject(string path)
    {
        try
        {
            XDocument document = XDocument.Load(path);
            XNamespace ns = document.Root?.Name.Namespace ?? XNamespace.None;
            string assembly = document.Descendants(ns + "AssemblyName").Select(node => node.Value.Trim()).FirstOrDefault()
                ?? Path.GetFileNameWithoutExtension(path);
            string[] hints = document.Descendants(ns + "HintPath")
                .Select(node => node.Value.Trim())
                .Where(value => value.Length > 0)
                .ToArray();
            string[] references = document.Descendants(ns + "ProjectReference")
                .Select(node => (string?)node.Attribute("Include"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>()
                .ToArray();
            return new ProjectFile(assembly, hints, references);
        }
        catch (Exception exception) when (exception is IOException or System.Xml.XmlException)
        {
            return new ProjectFile(Path.GetFileNameWithoutExtension(path), [], []);
        }
    }

    private sealed record ProjectFile(string AssemblyName, string[] HintPaths, string[] ProjectReferences);
}

public sealed record ProjectGraphSnapshot(
    IReadOnlyList<string> Projects,
    IReadOnlyDictionary<string, HashSet<string>> Dependencies,
    IReadOnlyDictionary<string, HashSet<string>> Dependents)
{
    public bool Contains(string project) => Dependencies.ContainsKey(project);
}
