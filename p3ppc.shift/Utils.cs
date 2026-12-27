using p3ppc.shift.Configuration;
using Reloaded.Memory.SigScan.ReloadedII.Interfaces;
using Reloaded.Mod.Interfaces;
using System.Diagnostics;
using System.Drawing;

namespace p3ppc.shift;

internal static unsafe class Utils
{
    private static ILogger _logger = null!;
    private static Config _config = null!;
    private static IStartupScanner _startupScanner = null!;
    private static nint _baseAddress;

    internal static bool DebugEnabled => _config.DebugLogging;

    internal static bool Initialise(ILogger logger, Config config, IModLoader modLoader)
    {
        _logger = logger;
        _config = config;
        using (var process = Process.GetCurrentProcess())
        {
            _baseAddress = process.MainModule!.BaseAddress;
        }

        var scannerController = modLoader.GetController<IStartupScanner>();
        if (scannerController == null || !scannerController.TryGetTarget(out var startupScanner))
        {
            LogError("Couldn't get the Reloaded signature scanner, so Shift can't load.");
            return false;
        }

        _startupScanner = startupScanner;
        return true;
    }

    internal static void UpdateConfig(Config config) => _config = config;

    internal static void Log(string message) => _logger.WriteLine($"[Shift] {message}");

    internal static void LogDebug(string message)
    {
        if (DebugEnabled)
        {
            _logger.WriteLine($"[Shift] {message}");
        }
    }

    internal static void LogWarning(string message) => _logger.WriteLine($"[Shift] {message}", Color.Goldenrod);

    internal static void LogError(string message) => _logger.WriteLine($"[Shift] {message}", Color.Red);

    internal static void LogError(string message, Exception exception) => _logger.WriteLine($"[Shift] {message}{Environment.NewLine}{exception}", Color.Red);

    internal static void SigScan(string pattern, string name, Action<nint> action)
    {
        _startupScanner.AddMainModuleScan(pattern, result =>
        {
            if (!result.Found)
            {
                LogError($"Couldn't find {name}, so the part of Shift that needs it is off.");
                return;
            }

            nint address = _baseAddress + result.Offset;
            LogDebug($"Found {name} at 0x{(nuint)address:X}.");
            action(address);
        });
    }

    // ptrAddress points at the four-byte displacement, not the instruction.
    internal static nuint GetGlobalAddress(nint ptrAddress) => (nuint)(ptrAddress + *(int*)ptrAddress + 4);
}
