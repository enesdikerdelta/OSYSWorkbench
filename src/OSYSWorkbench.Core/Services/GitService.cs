using System.Globalization;
using OSYSWorkbench.Core.Models;

namespace OSYSWorkbench.Core.Services;

public sealed class GitService(IProcessRunner processRunner)
{
    private static readonly string[] SinceFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd HH:mm:ss"
    ];

    public async Task<string> GetRepositoryRootAsync(string path, CancellationToken cancellationToken)
    {
        string workingDirectory = Path.GetFullPath(path);
        ProcessResult result = await RunGitAsync(workingDirectory, cancellationToken, "rev-parse", "--show-toplevel");
        EnsureSuccess(result, "The selected directory is not a Git repository.");
        return Path.GetFullPath(result.OutputLines().Single());
    }

    public async Task<string> ResolveCommitAsync(string repository, string revision, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(repository, cancellationToken, "rev-parse", "--verify", $"{revision}^{{commit}}");
        EnsureSuccess(result, $"Invalid commit or revision: {revision}");
        return result.OutputLines().Single();
    }

    public async Task<string> FindFirstCommitSinceAsync(string repository, string since, CancellationToken cancellationToken)
    {
        string normalized = NormalizeSince(since);
        ProcessResult result = await RunGitAsync(repository, cancellationToken,
            "log", $"--since={normalized}", "--reverse", "--format=%H");
        EnsureSuccess(result, "Unable to read Git history.");
        return result.OutputLines().FirstOrDefault()
            ?? throw new InvalidOperationException($"No commits found on or after {normalized}.");
    }

    public async Task<string?> TryGetParentAsync(string repository, string commit, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(repository, cancellationToken, "rev-parse", "--verify", $"{commit}^");
        return result.IsSuccess ? result.OutputLines().Single() : null;
    }

    public async Task<IReadOnlyList<CommitInfo>> GetCommitsAsync(
        string repository,
        string from,
        string to,
        bool includeFrom,
        CancellationToken cancellationToken)
    {
        string? parent = includeFrom ? await TryGetParentAsync(repository, from, cancellationToken) : null;
        string range = includeFrom && parent is null ? to : $"{parent ?? from}..{to}";
        ProcessResult result = await RunGitAsync(
            repository,
            cancellationToken,
            "log",
            "--reverse",
            "--format=%H%x09%cI%x09%s",
            range);
        EnsureSuccess(result, "Unable to read commit messages.");

        var commits = new List<CommitInfo>();
        foreach (string line in result.OutputLines())
        {
            string[] parts = line.Split('\t', 3);
            if (parts.Length < 3)
            {
                continue;
            }

            DateTimeOffset committedAt = DateTimeOffset.Parse(parts[1], CultureInfo.InvariantCulture);
            commits.Add(new CommitInfo(parts[0], committedAt, parts[2]));
        }

        return commits;
    }

    public async Task<int> CountCommitsAsync(
        string repository,
        string fromExclusive,
        string to,
        CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(
            repository,
            cancellationToken,
            "rev-list",
            "--count",
            $"{fromExclusive}..{to}");
        EnsureSuccess(result, "Unable to count commits.");
        return int.Parse(result.OutputLines().Single(), CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<string>> GetChangedFilesAsync(
        string repository,
        string from,
        string to,
        bool includeFrom,
        CancellationToken cancellationToken)
    {
        string? parent = includeFrom ? await TryGetParentAsync(repository, from, cancellationToken) : null;

        if (!includeFrom || parent is not null)
        {
            string rangeStart = parent ?? from;
            ProcessResult diff = await RunGitAsync(repository, cancellationToken,
                "diff", "--name-only", rangeStart, to);
            EnsureSuccess(diff, "Unable to determine changed files.");

            ProcessResult touched = await RunGitAsync(repository, cancellationToken,
                "log", "--name-only", "--pretty=format:", $"{rangeStart}..{to}");
            EnsureSuccess(touched, "Unable to determine changed files.");

            return diff.OutputLines()
                .Concat(touched.OutputLines())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        ProcessResult result = await RunGitAsync(repository, cancellationToken,
            "log", "--format=", "--name-only", "--reverse", to);
        EnsureSuccess(result, "Unable to determine changed files.");
        return result.OutputLines().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<string>> GetLocalChangedFilesAsync(
        string repository,
        CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(
            repository,
            cancellationToken,
            "status",
            "--porcelain=v1",
            "-z",
            "-uall");
        EnsureSuccess(result, "Unable to read local changes.");
        return ParsePorcelain(result.StandardOutput);
    }

    public string ComputeLocalFingerprint(string repository, IReadOnlyList<string> localFiles)
    {
        var parts = new List<string>();
        foreach (string relative in localFiles.OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
        {
            string fullPath = Path.GetFullPath(Path.Combine(repository, relative));
            if (File.Exists(fullPath))
            {
                var info = new FileInfo(fullPath);
                parts.Add($"{relative}|{info.Length}|{info.LastWriteTimeUtc.Ticks}");
            }
            else
            {
                parts.Add($"{relative}|missing");
            }
        }

        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join('\n', parts)));
        return Convert.ToHexString(hash);
    }

    public async Task<string?> TryGetCurrentBranchAsync(string repository, CancellationToken cancellationToken)
    {
        string branch = await ReadCurrentBranchAsync(repository, cancellationToken);
        return branch == "HEAD" ? null : branch;
    }

    public async Task<IReadOnlyList<string>> ListLocalBranchesAsync(string repository, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(
            repository,
            cancellationToken,
            "branch",
            "--format=%(refname:short)");
        EnsureSuccess(result, "Unable to list branches.");
        return result.OutputLines()
            .Where(branch => !string.IsNullOrWhiteSpace(branch))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(branch => branch, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task CheckoutAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ProcessResult result = await RunGitAsync(repository, cancellationToken, "checkout", branch);
        EnsureSuccess(result, $"Unable to checkout {branch}.");
    }

    public static string? ResolveGitDirectory(string repository)
    {
        string gitPath = Path.Combine(repository, ".git");
        if (Directory.Exists(gitPath))
        {
            return gitPath;
        }

        if (!File.Exists(gitPath))
        {
            return null;
        }

        string text = File.ReadAllText(gitPath).Trim();
        const string prefix = "gitdir:";
        if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string gitDir = text[prefix.Length..].Trim();
        return Path.GetFullPath(Path.IsPathRooted(gitDir) ? gitDir : Path.Combine(repository, gitDir));
    }

    public async Task<bool> IsAncestorAsync(
        string repository,
        string ancestor,
        string descendant,
        CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(
            repository,
            cancellationToken,
            "merge-base",
            "--is-ancestor",
            ancestor,
            descendant);

        if (result.ExitCode is 0 or 1)
        {
            return result.ExitCode == 0;
        }

        throw new InvalidOperationException(
            $"Unable to compare Git history.{Environment.NewLine}{result.StandardError.Trim()}");
    }

    public async Task<string> GetSafeBranchFolderAsync(string repository, CancellationToken cancellationToken)
    {
        string branch = await ReadCurrentBranchAsync(repository, cancellationToken);
        return branch.Replace('/', '-').Replace('\\', '-');
    }

    public static string NormalizeSince(string value) =>
        ParseSince(value).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static DateTime ParseSince(string value)
    {
        if (!DateTime.TryParseExact(
                value.Trim(),
                SinceFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime parsed))
        {
            throw new ArgumentException(
                "Start date must use yyyy-MM-dd, yyyy-MM-dd HH:mm, or yyyy-MM-dd HH:mm:ss.");
        }

        return parsed;
    }

    public static string ShortCommit(string commit) =>
        commit.Length <= 8 ? commit : commit[..8];

    public static IReadOnlyList<string> ParsePorcelain(string output)
    {
        var files = new List<string>();
        string[] records = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < records.Length; index++)
        {
            string record = records[index];
            if (record.Length < 4)
            {
                continue;
            }

            string status = record[..2];
            string path = record[3..].Replace('/', Path.DirectorySeparatorChar);
            if (status.Contains('R') || status.Contains('C'))
            {
                if (index + 1 < records.Length)
                {
                    path = records[++index].Replace('/', Path.DirectorySeparatorChar);
                }
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                files.Add(path);
            }
        }

        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private async Task<string> ReadCurrentBranchAsync(string repository, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunGitAsync(repository, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD");
        EnsureSuccess(result, "Unable to determine the current branch.");
        return result.OutputLines().Single();
    }

    private Task<ProcessResult> RunGitAsync(
        string repository,
        CancellationToken cancellationToken,
        params string[] arguments) =>
        processRunner.RunAsync("git", arguments, repository, cancellationToken);

    private static void EnsureSuccess(ProcessResult result, string message)
    {
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"{message}{Environment.NewLine}{result.StandardError.Trim()}");
        }
    }
}
