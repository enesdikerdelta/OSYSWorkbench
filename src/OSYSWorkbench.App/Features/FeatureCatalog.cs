namespace OSYSWorkbench.App.Features;

public sealed class FeatureCatalog
{
    public FeatureCatalog(IEnumerable<IFeature> features)
    {
        Features = features.ToArray();
    }

    public IReadOnlyList<IFeature> Features { get; }

    public static FeatureCatalog CreateDefault() => new(
    [
        new ChangeBuildFeature(),
        new SettingsFeature()
    ]);
}
