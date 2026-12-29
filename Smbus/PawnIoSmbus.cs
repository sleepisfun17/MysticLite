using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MysticLite.Smbus;

public sealed class SmbusException : Exception
{
    public SmbusException(string message, int hresult = 0) : base(message) => HResult = hresult;
}

/// <summary>Owns a PawnIO executor handle; closed deterministically even on exceptions.</summary>
internal sealed class PawnIoHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport(PawnIoSmbus.Lib)]
    private static extern int pawnio_close(IntPtr handle);

    public PawnIoHandle() : base(ownsHandle: true) { }

    protected override bool ReleaseHandle() => pawnio_close(handle) >= 0;
}

/// <summary>Minimal user-mode SMBus access through the installed PawnIO driver (SmbusI801 module).</summary>
public sealed class PawnIoSmbus : IDisposable
{
    // Matches PawnIOLib.h: HRESULT pawnio_*(HANDLE/PHANDLE, ...); sizes are SIZE_T (nuint), buffers ULONG64.
    internal const string Lib = @"C:\Program Files\PawnIO\PawnIOLib.dll";

    [DllImport(Lib)] private static extern int pawnio_open(out PawnIoHandle handle);
    [DllImport(Lib)] private static extern int pawnio_load(PawnIoHandle handle, byte[] blob, nuint size);
    [DllImport(Lib)] private static extern int pawnio_execute(PawnIoHandle handle,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        ulong[] input, nuint inSize, ulong[] output, nuint outSize, out nuint returnSize);

    private const ulong SizeByte = 1;
    private const ulong SizeByteData = 2;
    private const ulong SizeWordData = 3;
    private const ulong Read = 1;
    private const ulong Write = 0;

    /// <summary>Cross-process SMBus lock shared by OpenRGB, HWiNFO and others (name from OpenRGB's i2c_smbus sources).</summary>
    private const string GlobalMutexName = @"Global\Access_SMBUS.HTP.Method";
    private static readonly TimeSpan MutexTimeout = TimeSpan.FromSeconds(3);

    private PawnIoHandle _handle = null!;
    private Mutex? _busMutex;
    private bool _busMutexHeld;

    /// <summary>
    /// Takes the shared bus lock for this object's lifetime so our multi-register writes are not interleaved with
    /// another tool's. Must be disposed on the thread that opened it (Mutex ownership is thread-affine).
    /// </summary>
    private void AcquireBusMutex(TimeSpan timeout)
    {
        try
        {
            _busMutex = new Mutex(false, GlobalMutexName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            MysticLite.Services.AppLog.Warn("smbus", $"shared SMBus mutex unavailable, continuing without it: {ex.Message}");
            return;
        }

        try
        {
            _busMutexHeld = _busMutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            _busMutexHeld = true; // previous owner died; we own it now
        }

        if (!_busMutexHeld)
        {
            _busMutex.Dispose();
            _busMutex = null;
            throw new SmbusException("The SMBus is busy (another RGB/monitoring tool is using it). Try again in a moment.");
        }
    }

    private static readonly ConcurrentDictionary<string, byte[]> ModuleBlobCache = new(StringComparer.OrdinalIgnoreCase);
    private static string? _cachedModuleName;

    public static PawnIoSmbus OpenAny(string modulesDir, out string moduleUsed, TimeSpan? mutexTimeout = null)
    {
        if (_cachedModuleName is { } cached)
        {
            string cachedPath = Path.Combine(modulesDir, cached);
            if (File.Exists(cachedPath))
            {
                try
                {
                    var smbus = Open(cachedPath, mutexTimeout);
                    moduleUsed = cached;
                    return smbus;
                }
                catch
                {
                    _cachedModuleName = null;
                }
            }
        }

        string[] candidates = ["SmbusI801.bin", "SmbusPIIX4.bin"];
        Exception? lastError = null;
        foreach (string name in candidates)
        {
            string fullPath = Path.Combine(modulesDir, name);
            if (!File.Exists(fullPath)) continue;
            try
            {
                var smbus = Open(fullPath, mutexTimeout);
                _cachedModuleName = name;
                moduleUsed = name;
                return smbus;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }
        throw lastError ?? new SmbusException($"No PawnIO SMBus module found in {modulesDir}.");
    }

    public static PawnIoSmbus Open(string modulePath, TimeSpan? mutexTimeout = null)
    {
        if (!File.Exists(Lib)) throw new SmbusException("PawnIO is not installed.");

        var s = new PawnIoSmbus();
        s.AcquireBusMutex(mutexTimeout ?? MutexTimeout);
        int hr;
        try
        {
            hr = pawnio_open(out s._handle);
            if (hr < 0) throw new SmbusException($"pawnio_open failed: 0x{hr:X8}", hr);
        }
        catch
        {
            s.Dispose();
            throw;
        }

        try
        {
            byte[] blob = ModuleBlobCache.GetOrAdd(modulePath, File.ReadAllBytes);
            hr = pawnio_load(s._handle, blob, (nuint)blob.Length);
            if (hr < 0) throw new SmbusException($"pawnio_load failed: 0x{hr:X8}", hr);
        }
        catch
        {
            s.Dispose();
            throw;
        }
        return s;
    }

    private int Xfer(byte addr, ulong rw, byte command, ulong size, ulong data, out ulong result)
    {
        ulong[] input = new ulong[9];
        input[0] = addr; input[1] = rw; input[2] = command; input[3] = size; input[4] = data;
        ulong[] output = new ulong[5];
        int hr = pawnio_execute(_handle, "ioctl_smbus_xfer", input, 9, output, 5, out _);
        result = output[0];
        return hr;
    }

    /// <summary>Read-only "read byte data". Null when no device ACKs.</summary>
    public byte? ReadByteData(byte addr, byte command) =>
        Xfer(addr, Read, command, SizeByteData, 0, out ulong v) < 0 ? null : (byte)(v & 0xFF);

    /// <summary>Read-only "receive byte" probe (like i2cdetect). Null when no device ACKs.</summary>
    public byte? ReceiveByte(byte addr) =>
        Xfer(addr, Read, 0, SizeByte, 0, out ulong v) < 0 ? null : (byte)(v & 0xFF);

    public void WriteByteData(byte addr, byte command, byte value)
    {
        int hr = Xfer(addr, Write, command, SizeByteData, value, out _);
        if (hr < 0) throw new SmbusException($"SMBus write 0x{addr:X2}[0x{command:X2}] failed: 0x{hr:X8}", hr);
    }

    public void WriteWordData(byte addr, byte command, ushort value)
    {
        int hr = Xfer(addr, Write, command, SizeWordData, value, out _);
        if (hr < 0) throw new SmbusException($"SMBus word write 0x{addr:X2}[0x{command:X2}] failed: 0x{hr:X8}", hr);
    }

    // ---- ENE (G.Skill Trident Z RGB / ASUS Aura DRAM) register access ----
    public void EneSelect(byte addr, ushort reg) =>
        WriteWordData(addr, 0x00, (ushort)(((reg << 8) & 0xFF00) | ((reg >> 8) & 0x00FF)));

    public byte? EneRead(byte addr, ushort reg)
    {
        EneSelect(addr, reg);
        return ReadByteData(addr, 0x81);
    }

    /// <summary>Throws <see cref="SmbusException"/> if either the register select or the value write fails.</summary>
    public void EneWrite(byte addr, ushort reg, byte value)
    {
        EneSelect(addr, reg);
        WriteByteData(addr, 0x01, value);
    }

    /// <summary>OpenRGB's ENE detection test: registers 0xA0..0xAF read back 0..15.</summary>
    public bool LooksLikeEne(byte addr)
    {
        for (int i = 0xA0; i < 0xB0; i++)
        {
            if (ReadByteData(addr, (byte)i) != (byte)(i - 0xA0)) return false;
        }
        return true;
    }

    public void Dispose()
    {
        _handle?.Dispose();
        if (_busMutex is not null)
        {
            if (_busMutexHeld) _busMutex.ReleaseMutex();
            _busMutex.Dispose();
            _busMutex = null;
            _busMutexHeld = false;
        }
    }
}
