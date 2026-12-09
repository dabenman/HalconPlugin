namespace HalconPlugin;

public sealed class HalconInstallation
{
    public const string Release = "26.11";

    public string Root { get; }
    public string Examples { get; }
    public string NativeDirectory => Path.Combine(Root, "bin", "x64-win64");

    public HalconInstallation()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string? configured = Environment.GetEnvironmentVariable("HALCON_PLUGIN_ROOT");
        string? inherited = Environment.GetEnvironmentVariable("HALCONROOT");
        string? found = new[]
        {
            configured, inherited?.Contains("26.11", StringComparison.OrdinalIgnoreCase) == true ? inherited : null,
            Path.Combine(user, "AppData", "Local", "Programs", "MVTec", "HALCON-26.11-Progress-Steady"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MVTec", "HALCON-26.11-Progress-Steady")
        }.FirstOrDefault(path => path is not null && File.Exists(Path.Combine(path, "bin", "x64-win64", "halcon.dll")));
        Root = Path.GetFullPath(configured ?? found ?? throw new PluginException("runtime_missing",
            "Install HALCON 26.11 x64 or set HALCON_PLUGIN_ROOT to its installation directory."));
        if (!File.Exists(Path.Combine(NativeDirectory, "halcon.dll")))
            throw new PluginException("runtime_missing", "The configured HALCON directory lacks bin/x64-win64/halcon.dll.");

        Examples = Path.GetFullPath(Environment.GetEnvironmentVariable("HALCON_PLUGIN_EXAMPLES") ??
            Path.Combine(roaming, "MVTec", new DirectoryInfo(Root).Name, "examples"));
    }

    public void Configure(IDictionary<string, string?> environment)
    {
        environment["HALCONROOT"] = Root;
        environment["HALCONARCH"] = "x64-win64";
        environment["HALCONEXAMPLES"] = Examples;
        environment["HALCONIMAGES"] = Path.Combine(Examples, "images");
        environment["PATH"] = NativeDirectory + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
    }
}
