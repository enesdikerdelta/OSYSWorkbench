namespace OSYSWorkbench.Core.Models;

public sealed record CommitInfo(string Sha, DateTimeOffset CommittedAt, string Message)
{
    public string ShortSha => Sha.Length <= 8 ? Sha : Sha[..8];
}
