// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.

using System.Runtime.InteropServices;
using GameInputSharp.Core.Native;

namespace GameInputSharp.Abstractions;

/// <summary>Report info returned from <see cref="RawDeviceReport.GetReportInfo"/>.</summary>
public struct RawDeviceReportInfo
{
    /// <summary>Report kind (input or output).</summary>
    public RawDeviceReportKind Kind;

    /// <summary>Report ID.</summary>
    public uint Id;

    /// <summary>Report data size in bytes.</summary>
    public uint Size;
}

/// <summary>Kind of raw device report (matches GameInputRawDeviceReportKind).</summary>
public enum RawDeviceReportKind
{
    /// <summary>Input report.</summary>
    InputReport = 0,

    /// <summary>Output report.</summary>
    OutputReport = 1
}

/// <summary>Wraps a native raw device report (IGameInputRawDeviceReport). Create via device.CreateRawDeviceReport(); dispose when done.</summary>
/// <remarks>Exposes GetReportInfo, GetRawDataSize, GetRawData, SetRawData. Use with GamepadDevice.SendRawDeviceOutput (or the same on keyboard/mouse) to send output reports. Raw data buffer size is capped at 8192 bytes for GetRawData/SetRawData to reduce DoS (see docs/SECURITY.md).</remarks>
public sealed unsafe class RawDeviceReport : IDisposable
{
    private const int MaxRawReportDataSize = 8192;  // Security: cap to reduce DoS from huge buffers (docs/SECURITY.md)

    private IntPtr _ptr;
    private bool _disposed;

    /// <summary>Wraps a report and takes ownership of the caller's reference.</summary>
    /// <param name="reportPtr">Native IGameInputRawDeviceReport pointer, e.g. from <see cref="GameInputManager.GetRawReportFromReading"/>.</param>
    public RawDeviceReport(IntPtr reportPtr)
    {
        _ptr = reportPtr;
    }

    /// <summary>Native report pointer for use with IInputDevice.SendRawDeviceOutput or interop. Do not release; the wrapper owns it.</summary>
    public IntPtr UnsafePointer => _ptr;

    /// <summary>Gets the report metadata (kind, id, size).</summary>
    public bool GetReportInfo(out RawDeviceReportInfo info)
    {
        info = default;
        if (_disposed || _ptr == IntPtr.Zero)
            return false;
        new IGameInputRawDeviceReport(_ptr).GetReportInfo(out var native);
        info = new RawDeviceReportInfo
        {
            Kind = (RawDeviceReportKind)native.Kind,
            Id = native.Id,
            Size = native.Size
        };
        return true;
    }

    /// <summary>Gets the raw data size in bytes.</summary>
    public uint GetRawDataSize()
    {
        if (_disposed || _ptr == IntPtr.Zero)
            return 0;
        return (uint)Math.Min(new IGameInputRawDeviceReport(_ptr).GetRawDataSize(), uint.MaxValue);
    }

    /// <summary>Reads raw report data into the buffer. Returns the number of bytes read, or 0 on failure.</summary>
    /// <remarks>Buffer size is capped at 8192 bytes; larger buffers return 0. See docs/SECURITY.md.</remarks>
    public uint GetRawData(byte[] buffer)
    {
        if (_disposed || _ptr == IntPtr.Zero || buffer == null || buffer.Length == 0)
            return 0;
        if (buffer.Length > MaxRawReportDataSize)
            return 0;
        fixed (byte* ptr = buffer)
            return (uint)Math.Min(new IGameInputRawDeviceReport(_ptr).GetRawData((nuint)buffer.Length, (IntPtr)ptr), (nuint)buffer.Length);
    }

    /// <summary>Writes raw report data from the buffer. Returns true on success.</summary>
    /// <remarks>Buffer size is capped at 8192 bytes; larger buffers return false. See docs/SECURITY.md.</remarks>
    public bool SetRawData(byte[] buffer)
    {
        if (_disposed || _ptr == IntPtr.Zero || buffer == null)
            return false;
        if (buffer.Length > MaxRawReportDataSize)
            return false;
        fixed (byte* ptr = buffer)
            return new IGameInputRawDeviceReport(_ptr).SetRawData((nuint)buffer.Length, (IntPtr)ptr);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        if (_ptr != IntPtr.Zero)
        {
            Marshal.Release(_ptr);
            _ptr = IntPtr.Zero;
        }
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
