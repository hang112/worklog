using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace Worklog.Desktop;

internal static class UpdatePackage
{
    // Match publish.ps1 exactly. Replace the desktop entry point last.
    internal static readonly string[] Files =
    [
        "Worklog.Desktop.dll", "Worklog.Desktop.deps.json", "Worklog.Desktop.runtimeconfig.json",
        "worklog.exe", "worklog.dll", "worklog.deps.json", "worklog.runtimeconfig.json",
        "Worklog.Core.dll", "Microsoft.Data.Sqlite.dll", "SQLitePCLRaw.core.dll", "SQLitePCLRaw.provider.winsqlite3.dll",
        "README.md", "CLI.md", "SUB2API.md", "LICENSE-lucide.txt", "Worklog.Desktop.exe"
    ];

    internal static void Extract(Stream zip, string emptyDestination, Version expectedVersion, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (expectedVersion.Build < 0 || expectedVersion.Revision > 0 ||
            new Version(expectedVersion.Major, expectedVersion.Minor, expectedVersion.Build) <= UpdateChecker.LocalVersion)
            throw new InvalidDataException();

        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count != Files.Length) throw new InvalidDataException();
        var missing = new HashSet<string>(Files, StringComparer.Ordinal);
        long remaining = 256L * 1024 * 1024;
        foreach (var entry in archive.Entries)
        {
            // Reject paths, aliases, duplicates, Windows reparse points and non-regular Unix files.
            if (!missing.Remove(entry.FullName) || entry.IsEncrypted ||
                (entry.ExternalAttributes & (int)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x8000) ||
                entry.Length <= 0 || entry.Length > remaining || entry.CompressedLength <= 0)
                throw new InvalidDataException();
            remaining -= entry.Length;
        }

        var buffer = new byte[65536];
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            string path = Path.Combine(emptyDestination, entry.FullName);
            using (var input = entry.Open())
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                uint crc = uint.MaxValue;
                int read;
                while ((read = input.Read(buffer)) != 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (output.Position + read > entry.Length) throw new InvalidDataException();
                    foreach (byte b in buffer.AsSpan(0, read)) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                    output.Write(buffer, 0, read);
                }
                if (output.Position != entry.Length || ~crc != entry.Crc32) throw new InvalidDataException();
            }
            ValidateFile(path, expectedVersion);
        }
    }

    static void ValidateFile(string path, Version expected)
    {
        try
        {
            switch (Path.GetExtension(path))
            {
                case ".dll":
                    // Read the assembly identity without loading any code from the download.
                    var identity = AssemblyName.GetAssemblyName(path);
                    if (identity.Name != Path.GetFileNameWithoutExtension(path) ||
                        identity.Name == "Worklog.Desktop" &&
                        identity.Version != new Version(expected.Major, expected.Minor, expected.Build, 0))
                        throw new InvalidDataException();
                    break;
                case ".exe":
                    using (var pe = new PEReader(File.OpenRead(path)))
                    {
                        var machine = RuntimeInformation.ProcessArchitecture switch
                        {
                            Architecture.X64 => Machine.Amd64, Architecture.X86 => Machine.I386,
                            Architecture.Arm64 => Machine.Arm64, _ => throw new InvalidDataException()
                        };
                        if (!pe.PEHeaders.IsExe || pe.PEHeaders.CoffHeader.Machine != machine ||
                            FileVersionInfo.GetVersionInfo(path).OriginalFilename != Path.GetFileNameWithoutExtension(path) + ".dll")
                            throw new InvalidDataException();
                    }
                    break;
                case ".json":
                    using (var file = File.OpenRead(path))
                    using (var json = JsonDocument.Parse(file))
                    {
                        string key = path.EndsWith(".deps.json", StringComparison.Ordinal) ? "targets" : "runtimeOptions";
                        if (json.RootElement.ValueKind != JsonValueKind.Object ||
                            !json.RootElement.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Object)
                            throw new InvalidDataException();
                    }
                    break;
            }
        }
        catch (Exception e) when (e is BadImageFormatException or JsonException or FileLoadException)
        {
            throw new InvalidDataException("Invalid Worklog package", e);
        }
    }

    // ZipArchiveEntry.Open does not verify the ZIP CRC on read.
    static readonly uint[] CrcTable = CreateCrcTable();
    static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint v = i;
            for (int bit = 0; bit < 8; bit++) v = (v >> 1) ^ ((v & 1) == 0 ? 0u : 0xedb88320u);
            table[i] = v;
        }
        return table;
    }
}
