using System.Runtime.InteropServices;

namespace HumankindArena.Orchestrator;

// Only the prepared match operator can pause for storage. This check never writes
// to the recording volume or the game, and does not grant permission to resume.
internal static class RecordingSpace
{
    internal const long GiB = 1L << 30;
    internal const string PauseReason = "RecordingSpaceLow";
    internal enum Pause { None, Manual, Space }
    internal readonly record struct Capacity(long Available, long Total)
    {
        internal long Reserve => Math.Min(25 * GiB, Total / 10);
        internal bool Valid => Total > 0 && Available >= 0 && Available <= Total;
        internal bool Low => Valid && (Available == 0 || Available < Reserve);
    }

    // Drive letters alone are insufficient for quota-limited users, junctions and
    // volumes mounted in folders. Windows returns quota-aware bytes for this path.
    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW",
        CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpace(string path, out ulong available, out ulong total, out ulong unused);

    internal static Capacity? Measure(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        try
        {
            // An output folder may only be created once the handoff is claimed.
            var parent = new DirectoryInfo(Path.GetFullPath(directory));
            while (parent != null && !parent.Exists)
            {
                if (File.Exists(parent.FullName)) return null;
                parent = parent.Parent;
            }
            if (parent == null) return null;
            Capacity result;
            if (OperatingSystem.IsWindows())
            {
                string path = parent.FullName;
                if (!Path.EndsInDirectorySeparator(path)) path += Path.DirectorySeparatorChar;
                if (!GetDiskFreeSpace(path, out var available, out var total, out _) ||
                    available > long.MaxValue || total > long.MaxValue) return null;
                result = new((long)available, (long)total);
            }
            else
            {
                var drive = new DriveInfo(parent.FullName);
                result = new(drive.AvailableFreeSpace, drive.TotalSize);
            }
            return result.Valid ? result : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException or DllNotFoundException or EntryPointNotFoundException)
        {
            System.Diagnostics.Trace.TraceWarning("Recording capacity probe failed ({0}).", e.GetType().Name);
            return null;
        }
    }

    private static bool BelowReserve(Capacity? reading)
    {
        if (reading is not { Valid: true } current)
        {
            Console.Error.WriteLine("[Arena] Recording space unavailable. Check the recording volume manually.");
            return false;
        }
        if (!current.Low) return false;
        Console.Error.WriteLine(FormattableString.Invariant(
            $"[Arena] Recording space low. Available {current.Available} bytes, reserve {current.Reserve} bytes."));
        return true;
    }

    internal static void Require(string directory) => Require(Measure(directory));

    internal static void Require(Capacity? reading)
    {
        if (BelowReserve(reading))
            throw new InvalidOperationException("Low recording space. Free space before starting or resuming a prepared match.");
    }

    // Call only after recording a fully completed turn and checking for game end.
    // Preserve the operator's flag semantics even if the same turn runs low.
    internal static Pause AtBoundary(bool prepared, bool hasNextTurn, bool requested,
        string directory, Func<string, Capacity?>? probe = null)
    {
        if (prepared && !hasNextTurn) return Pause.None;
        if (requested) return Pause.Manual;
        if (!prepared) return Pause.None;
        return BelowReserve((probe ?? Measure)(directory)) ? Pause.Space : Pause.None;
    }
}
