using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

public interface INativeProgramTransfer
{
    Task ProbeAsync(CancellationToken token);
    Task UploadAsync(string source, string name, CancellationToken token);
    Task DownloadAsync(string target, string destination, CancellationToken token);
}

public static class NativeProgramTransfer
{
    public static INativeProgramTransfer Create(MachineProfile profile, string? focasLibrary = null) => profile.Connection switch
    {
        ConnectionKind.FanucFocas => new FocasProgramTransfer(profile, focasLibrary ?? Environment.GetEnvironmentVariable("OPENCNC_FOCAS_DLL")),
        ConnectionKind.HeidenhainLsv2 => new Lsv2ProgramTransfer(profile, Environment.GetEnvironmentVariable("OPENCNC_LSV2_PYTHON")),
        _ => throw new ArgumentException("Select a native CNC file-transfer profile.")
    };
}
