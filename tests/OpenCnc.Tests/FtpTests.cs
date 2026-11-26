using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Tests;
public sealed class TestCredentials : ICredentialStore
{
    public string Load(Guid id) => "test-only";
    public void Save(Guid id, string password) { }
    public void Delete(Guid id) { }
}
public class FtpTests
{
    [Fact]
    public async Task BrokenUploadNeverResumesOrReplays()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencnc-ftp-drop-" + Guid.NewGuid()); Directory.CreateDirectory(directory);
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        var script = Path.Combine(directory, "drop_server.py"); var commands = Path.Combine(directory, "commands.txt");
        await File.WriteAllTextAsync(script, """
            import sys
            from pyftpdlib.authorizers import DummyAuthorizer
            from pyftpdlib.handlers import FTPHandler, DTPHandler
            from pyftpdlib.servers import FTPServer
            root, port, log = sys.argv[1:]
            class DropData(DTPHandler):
                def handle_read(self):
                    super().handle_read()
                    if self.tot_bytes_received:
                        self.close()
                        self.cmd_channel.close()
                handle_read_event = handle_read
            class Handler(FTPHandler):
                dtp_handler = DropData
                def pre_process_command(self, line, cmd, arg):
                    if cmd in ('STOR', 'APPE', 'REST'):
                        with open(log, 'a') as f: f.write(cmd + '\n')
                    return super().pre_process_command(line, cmd, arg)
            auth = DummyAuthorizer()
            auth.add_user('test', 'test-only', root, perm='elradfmwMT')
            Handler.authorizer = auth
            FTPServer(('127.0.0.1', int(port)), Handler).serve_forever()
            """);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("OPENCNC_TEST_PYTHON") ?? "python") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { script, directory, port.ToString(), commands }) start.ArgumentList.Add(arg);
        using var server = Process.Start(start)!; var stderr = server.StandardError.ReadToEndAsync(); var stdout = server.StandardOutput.ReadToEndAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                if (server.HasExited) throw new Exception("FTP fault server failed: " + await stderr);
                try { using var probe = new TcpClient(); await probe.ConnectAsync(IPAddress.Loopback, port, timeout.Token); break; }
                catch (SocketException) { await Task.Delay(50, timeout.Token); }
            }
            var local = Path.Combine(directory, "source.nc");
            await using (var file = File.Create(local)) file.SetLength(32 * 1024 * 1024);
            var profile = new MachineProfile { Host = "127.0.0.1", Port = port, Connection = ConnectionKind.Ftp, Ftp = new() { Username = "test", ConnectRetries = 2, TimeoutSeconds = 3 } };
            var error = await Record.ExceptionAsync(() => new FtpAdapter(profile, new TestCredentials()).UploadAsync(local, "/remote.nc", false, token: timeout.Token));
            Assert.NotNull(error); Assert.False(error is OperationCanceledException, "Upload should detect disconnect before the test deadline.");
            Assert.Equal(new[] { "STOR" }, await File.ReadAllLinesAsync(commands, timeout.Token));
            Assert.True(new FileInfo(Path.Combine(directory, "remote.nc")).Length < new FileInfo(local).Length);
        }
        finally { if (!server.HasExited) server.Kill(true); await server.WaitForExitAsync(); Directory.Delete(directory, true); }
    }

    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task UploadDownloadRenameDeleteAndOverwriteProtection(bool passive)
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencnc-ftp-" + Guid.NewGuid()); Directory.CreateDirectory(directory);
        var serverRoot = Path.Combine(directory, "server"); Directory.CreateDirectory(serverRoot);
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        var python = Environment.GetEnvironmentVariable("OPENCNC_TEST_PYTHON") ?? "python";
        var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-m", "pyftpdlib", "-i", "127.0.0.1", "-p", port.ToString(), "-u", "test", "-P", "test-only", "-w", "-d", serverRoot }) start.ArgumentList.Add(arg);
        using var server = Process.Start(start) ?? throw new InvalidOperationException("Install test dependency: python -m pip install pyftpdlib==2.1.0");
        var stdout = server.StandardOutput.ReadToEndAsync(); var stderr = server.StandardError.ReadToEndAsync();
        try
        {
            using var timeout = new CancellationTokenSource(20000);
            while (true)
            {
                if (server.HasExited) throw new Exception("FTP test server failed: " + await stderr);
                try { using var probe = new TcpClient(); await probe.ConnectAsync(IPAddress.Loopback, port, timeout.Token); break; }
                catch (SocketException) { await Task.Delay(50, timeout.Token); }
            }
            var p = new MachineProfile { Host = "127.0.0.1", Port = port, Connection = ConnectionKind.Ftp, Ftp = new() { Username = "test", Passive = passive, ConnectRetries = 0 } };
            var ftp = new FtpAdapter(p, new TestCredentials()); var local = Path.Combine(directory, "source.nc"); var download = Path.Combine(directory, "received.nc");
            var data = Enumerable.Range(0, 4096).Select(i => (byte)(i % 256)).ToArray(); await File.WriteAllBytesAsync(local, data, timeout.Token);
            await ftp.UploadAsync(local, "/O1001.nc", false, token: timeout.Token);
            Assert.Contains(await ftp.ListAsync("/", timeout.Token), f => f.Name == "O1001.nc");
            await Assert.ThrowsAsync<IOException>(() => ftp.UploadAsync(local, "/O1001.nc", false, token: timeout.Token));
            await ftp.DownloadAsync("/O1001.nc", download, token: timeout.Token); Assert.Equal(data, await File.ReadAllBytesAsync(download, timeout.Token));
            await ftp.RenameAsync("/O1001.nc", "/O1002.nc", timeout.Token);
            await Assert.ThrowsAsync<InvalidOperationException>(() => ftp.DeleteAsync("/O1002.nc", false, timeout.Token));
            await ftp.DeleteAsync("/O1002.nc", true, timeout.Token); Assert.Empty(await ftp.ListAsync("/", timeout.Token));
            Assert.Throws<ArgumentException>(() => ftp.RemotePath("/", "../bad.nc"));
        }
        finally { if (!server.HasExited) server.Kill(true); await server.WaitForExitAsync(); Directory.Delete(directory, true); }
    }
}
