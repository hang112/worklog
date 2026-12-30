using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Worklog.Desktop;

static class UpdatePackageChecks
{
    public static void Check(string pathToValidZip, Version expectedVersion)
    {
        var original = File.ReadAllBytes(pathToValidZip);
        var home = Directory.CreateTempSubdirectory("worklog-zip-");
        try
        {
            void Extract(byte[] bytes, Version version, CancellationToken cancellation = default)
            {
                string target = home.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
                using var stream = new MemoryStream(bytes, writable: false);
                UpdatePackage.Extract(stream, target, version, cancellation);
                if (!stream.CanRead || Directory.GetFiles(target).Length != UpdatePackage.Files.Length)
                    throw new Exception("Incomplete extraction or closed package stream");
            }
            void Reject(string reason, byte[] bytes, Version? version = null)
            {
                try { Extract(bytes, version ?? expectedVersion); }
                catch (InvalidDataException) { return; }
                throw new Exception("Accepted invalid package: " + reason);
            }
            byte[] Change(Action<ZipArchive> mutate)
            {
                using var stream = new MemoryStream();
                stream.Write(original);
                stream.Position = 0;
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true)) mutate(archive);
                return stream.ToArray();
            }
            byte[] Header(int offset, uint value)
            {
                // Change one central directory field without rebuilding or inflating the archive.
                byte[] bytes = (byte[])original.Clone();
                int start = bytes.AsSpan().LastIndexOf("README.md"u8) - 46;
                if (start < 0 || !bytes.AsSpan(start, 4).SequenceEqual("PK\x01\x02"u8))
                    throw new Exception("Missing README ZIP directory record");
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(start + offset), value);
                return bytes;
            }

            Extract(original, expectedVersion);
            try
            {
                Extract(original, expectedVersion, new CancellationToken(true));
                throw new Exception("Extraction ignored cancellation");
            }
            catch (OperationCanceledException) { }
            Reject("current version", original, UpdateChecker.LocalVersion);
            Reject("downgrade", original, new Version(0, 0, 0));
            Reject("version mismatch", original, new Version(expectedVersion.Major, expectedVersion.Minor, expectedVersion.Build + 1));
            Reject("truncated archive", original[..^12]);
            Reject("corrupt CRC", Header(16, 0));
            Reject("empty file", Header(24, 0));
            Reject("excessive expanded size", Header(24, 256 * 1024 * 1024));
            Reject("inconsistent length", Header(24, 1));
            Reject("Unix symlink", Header(38, 0xa0000000));
            Reject("Windows reparse point", Header(38, (uint)FileAttributes.ReparsePoint));
            Reject("missing dependency", Change(a => a.GetEntry("worklog.dll")!.Delete()));
            foreach (string name in new[] { "../outside.txt", "CLI.md", "worklog.sqlite3", "README.md:stream" })
                Reject(name, Change(a =>
                {
                    a.GetEntry("README.md")!.Delete();
                    using var file = a.CreateEntry(name).Open();
                    file.WriteByte(1);
                }));
            if (File.Exists(Path.Combine(home.FullName, "outside.txt"))) throw new Exception("ZIP escaped staging");
            foreach (string name in new[] { "Worklog.Desktop.exe", "worklog.dll", "Worklog.Desktop.runtimeconfig.json" })
                Reject("invalid " + name, Change(a =>
                {
                    using var file = a.GetEntry(name)!.Open();
                    file.Write("bad"u8);
                }));
        }
        finally { home.Delete(recursive: true); }
    }
}
