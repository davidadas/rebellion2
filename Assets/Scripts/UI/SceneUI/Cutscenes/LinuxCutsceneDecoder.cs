using System;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Owns the Linux decoder used for local MP4 cutscenes.
/// </summary>
internal sealed class LinuxCutsceneDecoder : IDisposable
{
    private const string _library = "rebellion-cutscene";
    private const int _errorCapacity = 1024;

    private readonly StringBuilder _error = new StringBuilder(_errorCapacity);
    private IntPtr _handle;

    /// <summary>
    /// Gets the message from the last failed poll.
    /// </summary>
    internal string Error => _error.ToString();

    /// <summary>
    /// Takes ownership of an initialized native player.
    /// </summary>
    /// <param name="handle">The native player to close on disposal.</param>
    private LinuxCutsceneDecoder(IntPtr handle)
    {
        _handle = handle;
    }

    /// <summary>
    /// Starts a local video, or reports why the Linux decoder was unavailable.
    /// </summary>
    /// <param name="url">The absolute file URL.</param>
    /// <param name="volume">The effective cutscene volume.</param>
    /// <param name="error">The startup error when the decoder could not open.</param>
    /// <returns>The live decoder, or null when startup failed.</returns>
    internal static LinuxCutsceneDecoder TryOpen(string url, float volume, out string error)
    {
        StringBuilder details = new StringBuilder(_errorCapacity);
        try
        {
            IntPtr handle = Open(url, volume, details, details.Capacity);
            error = details.ToString();
            return handle == IntPtr.Zero ? null : new LinuxCutsceneDecoder(handle);
        }
        catch (Exception exception)
            when (exception
                    is DllNotFoundException
                        or EntryPointNotFoundException
                        or BadImageFormatException
            )
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// Reads the most recent frame without waiting for the decoder.
    /// </summary>
    /// <param name="frame">The frame whose pixels remain valid until the next poll or disposal.</param>
    /// <returns>The decoder's current playback state.</returns>
    internal PlaybackState Poll(out Frame frame)
    {
        return Poll(_handle, out frame, _error, _error.Capacity);
    }

    /// <summary>
    /// Updates the volume of the synchronized audio stream.
    /// </summary>
    /// <param name="volume">The effective cutscene volume.</param>
    internal void SetVolume(float volume)
    {
        SetVolume(_handle, volume);
    }

    /// <summary>
    /// Stops playback and releases the pipeline and its current frame.
    /// </summary>
    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
            return;

        Close(_handle);
        _handle = IntPtr.Zero;
    }

    /// <summary>
    /// Opens the pipeline and begins decoding asynchronously.
    /// </summary>
    /// <param name="url">The absolute file URL.</param>
    /// <param name="volume">The effective cutscene volume.</param>
    /// <param name="error">The writable startup error buffer.</param>
    /// <param name="capacity">The error buffer capacity in bytes.</param>
    /// <returns>The pipeline handle, or zero if startup failed.</returns>
    [DllImport(
        _library,
        EntryPoint = "rebellion_cutscene_open",
        CallingConvention = CallingConvention.Cdecl
    )]
    private static extern IntPtr Open(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
        double volume,
        StringBuilder error,
        int capacity
    );

    /// <summary>
    /// Reads a frame, end of stream, or decoder failure from the native pipeline.
    /// </summary>
    /// <param name="handle">The open pipeline.</param>
    /// <param name="frame">The latest complete video frame when available.</param>
    /// <param name="error">The writable playback error buffer.</param>
    /// <param name="capacity">The error buffer capacity in bytes.</param>
    /// <returns>The current playback state.</returns>
    [DllImport(
        _library,
        EntryPoint = "rebellion_cutscene_poll",
        CallingConvention = CallingConvention.Cdecl
    )]
    private static extern PlaybackState Poll(
        IntPtr handle,
        out Frame frame,
        StringBuilder error,
        int capacity
    );

    /// <summary>
    /// Updates the pipeline's audio volume.
    /// </summary>
    /// <param name="handle">The open pipeline.</param>
    /// <param name="volume">The effective cutscene volume.</param>
    [DllImport(
        _library,
        EntryPoint = "rebellion_cutscene_set_volume",
        CallingConvention = CallingConvention.Cdecl
    )]
    private static extern void SetVolume(IntPtr handle, double volume);

    /// <summary>
    /// Stops and releases the native pipeline.
    /// </summary>
    /// <param name="handle">The open pipeline.</param>
    [DllImport(
        _library,
        EntryPoint = "rebellion_cutscene_close",
        CallingConvention = CallingConvention.Cdecl
    )]
    private static extern void Close(IntPtr handle);

    /// <summary>
    /// Describes the result of polling the Linux pipeline.
    /// </summary>
    internal enum PlaybackState
    {
        Error = -1,
        Waiting = 0,
        FrameReady = 1,
        Finished = 2,
    }

    /// <summary>
    /// Contains top-down, tightly packed RGBA pixels owned by the native player.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Frame
    {
        public IntPtr Pixels;
        public int Width;
        public int Height;
        public int ByteCount;
    }
}
