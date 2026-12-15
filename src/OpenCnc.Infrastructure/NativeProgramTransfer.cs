using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

public interface INativeProgramTransfer
{
    Task ProbeAsync(CancellationToken token);
    Task UploadAsync(string source, string name, CancellationToken token);
    Task DownloadAsync(string target, string destination, CancellationToken token);
}

public record CncDirectoryEntry(string Name, string FullPath, bool IsDirectory, long? Size, string Comment, bool CanOpen)
{
    public string Kind => IsDirectory ? "Folder" : CanOpen ? "Program" : "Restricted / other";
    public virtual bool CanDelete => false;
}

public interface INativeProgramDirectoryEditor : INativeProgramBrowser
{
    bool CanCreateFolder(string parent);
    Task<string> CreateFolderAsync(string parent, string name, CancellationToken token);
    Task DeleteEntryAsync(CncDirectoryEntry entry, CancellationToken token);
}

public interface INativeProgramBrowser : INativeProgramTransfer
{
    string InitialFolder { get; }
    string? ParentFolder(string folder);
    Task<IReadOnlyList<CncDirectoryEntry>> ListDirectoryAsync(string folder, CancellationToken token);
    Task<(string Text, bool Truncated)> PreviewAsync(CncDirectoryEntry entry, CancellationToken token);
    Task DownloadEntryAsync(CncDirectoryEntry entry, string destination, CancellationToken token);
}

public static class NativeProgramTransfer
{
    public static INativeProgramTransfer Create(MachineProfile profile, string? focasLibrary = null) => profile.Connection switch
    {
        ConnectionKind.FanucFocas => new FocasProgramTransfer(profile, FindFocasRuntime(focasLibrary)),
        ConnectionKind.HeidenhainLsv2 => new Lsv2ProgramTransfer(profile, BundledRuntime("LSV2", "python.exe") ??
            Environment.GetEnvironmentVariable("OPENCNC_LSV2_PYTHON")),
        ConnectionKind.MazakMatrixFolder => new MatrixFolderTransfer(profile),
        _ => throw new ArgumentException("Select a native CNC file-transfer profile.")
    };

    public static string? FindFocasRuntime(string? configuredPath = null)
    {
        if (Path.IsPathFullyQualified(configuredPath ?? "") && File.Exists(configuredPath)) return configuredPath;
        string? environment = Environment.GetEnvironmentVariable("OPENCNC_FOCAS_DLL");
        if (Path.IsPathFullyQualified(environment ?? "") && File.Exists(environment)) return environment;
        string? bundled = BundledRuntime("FANUC", "Fwlib64.dll");
        return bundled ?? (File.Exists(InstalledFocasRuntime) ? InstalledFocasRuntime : null);
    }

    public static string InstalledFocasRuntime => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenCncLink", "Runtimes", "FANUC-7.3.0.1", "Fwlib64.dll");

    private static string? BundledRuntime(string folder, string filename)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Runtimes", folder, filename);
        return File.Exists(path) ? path : null;
    }
}
