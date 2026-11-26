using FluentFTP;
using OpenCnc.Core;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenCnc.Infrastructure;
public record RemoteEntry(string Name, string FullPath, bool IsDirectory, long Size);

/// <summary>Each operation owns its FTP client. Only connection establishment is retried; uploads are never replayed.</summary>
public sealed class FtpAdapter(MachineProfile profile, ICredentialStore credentials)
{
    private async Task<AsyncFtpClient> ConnectAsync(CancellationToken token)
    {
        profile.Validate();
        var s = profile.Ftp;
        for (int attempt = 0; ; attempt++)
        {
            var client = new AsyncFtpClient(profile.Host, s.Username, credentials.Load(profile.Id), profile.Port);
            client.Config.DataConnectionType = s.Passive ? FtpDataConnectionType.AutoPassive : FtpDataConnectionType.AutoActive;
            client.Config.EncryptionMode = s.ExplicitTls ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
            client.Config.ConnectTimeout = client.Config.ReadTimeout = client.Config.DataConnectionConnectTimeout = client.Config.DataConnectionReadTimeout = s.TimeoutSeconds * 1000;
            client.Config.LogPassword = false;
            client.Encoding = Encoding.GetEncoding(s.EncodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            try { await client.Connect(token); return client; }
            catch (Exception) when (!token.IsCancellationRequested && attempt < s.ConnectRetries)
            { client.Dispose(); await Task.Delay(Math.Min(5000, 500 * (1 << attempt)), token); }
            catch { client.Dispose(); throw; }
        }
    }
    public string RemotePath(string directory, string filename)
    {
        if (filename is "." or ".." || filename.Contains('/') || filename.Contains('\\') || !Regex.IsMatch(filename, profile.Ftp.FilenamePattern, RegexOptions.None, TimeSpan.FromMilliseconds(100))) throw new ArgumentException("Filename does not meet this machine's configured restrictions.");
        if (directory.Any(c => c is '\r' or '\n' or '\0')) throw new ArgumentException("Invalid remote directory.");
        return directory.TrimEnd('/') + "/" + filename;
    }
    public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string directory, CancellationToken token = default)
    {
        using var client = await ConnectAsync(token);
        var entries = await client.GetListing(directory, token);
        return entries.Where(e => e.Name is not ("." or "..")).Select(e => new RemoteEntry(e.Name, e.FullName, e.Type == FtpObjectType.Directory, e.Size)).ToArray();
    }
    public async Task<bool> ExistsAsync(string remotePath, CancellationToken token = default)
    { using var client = await ConnectAsync(token); return await client.FileExists(remotePath, token); }
    public async Task UploadAsync(string local, string remote, bool overwriteConfirmed, IProgress<double>? progress = null, CancellationToken token = default)
    {
        using var client = await ConnectAsync(token);
        if (await client.FileExists(remote, token) && !overwriteConfirmed) throw new IOException("Remote file exists. Explicit overwrite confirmation is required.");
        // High-level UploadFile can resume a broken data connection internally. Use exactly one
        // STOR stream: a failed/ambiguous transfer must be inspected by the operator, never replayed.
        await using var source = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read, 32768, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (var destination = await client.OpenWrite(remote, FtpDataType.Binary, -1L, token))
            await CopyOnceAsync(source, destination, source.Length, progress, token);
        await RequireCompletionAsync(client, token);
        var remoteSize = await client.GetFileSize(remote, -1, token);
        if (remoteSize < 0) throw new IOException("Upload accepted, but server SIZE verification is unsupported. Verify the remote file manually.");
        if (remoteSize != source.Length) throw new IOException("Remote file size differs from local file. Inspect the partial remote file before retrying.");
        progress?.Report(100);
    }
    public async Task DownloadAsync(string remote, string local, IProgress<double>? progress = null, CancellationToken token = default)
    {
        if (File.Exists(local)) throw new IOException("Choose a new destination filename; existing local files are preserved.");
        using var client = await ConnectAsync(token);
        var partial = local + ".partial-" + Guid.NewGuid().ToString("N");
        var remoteSize = await client.GetFileSize(remote, -1, token);
        await using (var destination = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32768, FileOptions.Asynchronous))
        await using (var source = await client.OpenRead(remote, FtpDataType.Binary, 0L, remoteSize, token))
            await CopyOnceAsync(source, destination, remoteSize, progress, token);
        await RequireCompletionAsync(client, token);
        if (remoteSize < 0 || remoteSize != new FileInfo(partial).Length) throw new IOException($"Remote SIZE verification unavailable or mismatched. Partial file retained: {partial}");
        File.Move(partial, local, false);
        progress?.Report(100);
    }
    private static async Task CopyOnceAsync(Stream source, Stream destination, long length, IProgress<double>? progress, CancellationToken token)
    {
        byte[] buffer = new byte[32768]; long copied = 0;
        while (true)
        {
            var count = await source.ReadAsync(buffer, token); if (count == 0) break;
            await destination.WriteAsync(buffer.AsMemory(0, count), token); copied += count;
            // Reserve 100% for the server's completion response and SIZE validation.
            if (length > 0) progress?.Report(Math.Min(99, copied * 100d / length));
        }
        await destination.FlushAsync(token);
    }
    private static async Task RequireCompletionAsync(AsyncFtpClient client, CancellationToken token)
    {
        var reply = await client.GetReply(token);
        if (reply.Code is not ("226" or "250"))
            throw new IOException("FTP did not confirm data-transfer completion. Inspect the partial file before retrying; no automatic replay was attempted.");
    }
    public async Task RenameAsync(string remote, string newRemote, CancellationToken token = default)
    {
        using var client = await ConnectAsync(token);
        if (await client.FileExists(newRemote, token)) throw new IOException("Rename destination already exists.");
        await client.Rename(remote, newRemote, token);
    }
    public async Task DeleteAsync(string remote, bool confirmed, CancellationToken token = default)
    {
        if (!confirmed) throw new InvalidOperationException("Deletion requires explicit operator confirmation.");
        using var client = await ConnectAsync(token); await client.DeleteFile(remote, token);
    }
}
