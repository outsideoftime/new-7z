namespace New7z.App;

/// <summary>Distinguishes the Microsoft Store (MSIX) build from the standalone build.</summary>
internal static class AppEnvironment
{
#if STORE_PACKAGE
    // The Store build must never self-update, even when launched directly by the shell host.
    public const bool IsStoreBuild=true;
#else
    public const bool IsStoreBuild=false;
#endif
    public static bool IsPackaged=>IsStoreBuild;
}
