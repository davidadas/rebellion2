#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
#define MAC_DIALOGS
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Presents macOS sheets or native Windows and Linux dialogs on the UI thread.
/// </summary>
internal static class ContentEditorFileDialog
{
#if MAC_DIALOGS
    private enum DialogKind
    {
        OpenFile,
        OpenFolder,
        SaveFile,
    }
#else
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFilter
    {
        [MarshalAs(UnmanagedType.LPUTF8Str)]
        public string Name;

        [MarshalAs(UnmanagedType.LPUTF8Str)]
        public string Specification;
    }

    /// <summary>
    /// Invokes a native selection operation after initialization.
    /// </summary>
    /// <param name="path">The library-owned UTF-8 selection.</param>
    /// <returns>The native result code.</returns>
    private delegate int SelectPath(out IntPtr path);
#endif

    /// <summary>
    /// Chooses one existing file using the supplied extension filter.
    /// </summary>
    /// <param name="directory">The suggested starting directory.</param>
    /// <param name="extensions">The supported extensions.</param>
    /// <param name="cancellationToken">Cancels the pending selection.</param>
    /// <returns>The selected path, or null when canceled.</returns>
    internal static Task<string> OpenFileAsync(
        string directory,
        IEnumerable<string> extensions,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        string specification = FilterSpecification(extensions);
#if MAC_DIALOGS
        return SelectAsync(DialogKind.OpenFile, directory, null, specification, cancellationToken);
#else
        NativeFilter[] filters = CreateFilters(specification);
        return Task.FromResult(
            Select(
                (out IntPtr path) => OpenDialog(out path, filters, (uint)filters.Length, directory)
            )
        );
#endif
    }

    /// <summary>
    /// Chooses a directory using the operating system's folder picker.
    /// </summary>
    /// <param name="directory">The suggested starting directory.</param>
    /// <param name="cancellationToken">Cancels the pending selection.</param>
    /// <returns>The selected directory, or null when canceled.</returns>
    internal static Task<string> OpenFolderAsync(
        string directory,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
#if MAC_DIALOGS
        return SelectAsync(DialogKind.OpenFolder, directory, null, null, cancellationToken);
#else
        return Task.FromResult(Select((out IntPtr path) => PickFolder(out path, directory)));
#endif
    }

    /// <summary>
    /// Chooses an output file, including the operating system's replacement confirmation.
    /// </summary>
    /// <param name="directory">The suggested starting directory.</param>
    /// <param name="name">The suggested filename.</param>
    /// <param name="extensions">The supported extensions.</param>
    /// <param name="cancellationToken">Cancels the pending selection.</param>
    /// <returns>The selected output path, or null when canceled.</returns>
    internal static Task<string> SaveFileAsync(
        string directory,
        string name,
        IEnumerable<string> extensions,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        string specification = FilterSpecification(extensions);
#if MAC_DIALOGS
        return SelectAsync(DialogKind.SaveFile, directory, name, specification, cancellationToken);
#else
        NativeFilter[] filters = CreateFilters(specification);
        return Task.FromResult(
            Select(
                (out IntPtr path) =>
                    SaveDialog(out path, filters, (uint)filters.Length, directory, name)
            )
        );
#endif
    }

    /// <summary>
    /// Normalizes extension lists for both native backends.
    /// </summary>
    /// <param name="extensions">The supported extensions.</param>
    /// <returns>A comma-separated list without leading dots.</returns>
    private static string FilterSpecification(IEnumerable<string> extensions) =>
        string.Join(
            ",",
            (extensions ?? Array.Empty<string>())
                .Select(extension => extension.TrimStart('.'))
                .Where(extension => !string.IsNullOrWhiteSpace(extension))
                .Distinct(StringComparer.OrdinalIgnoreCase)
        );

#if MAC_DIALOGS
    /// <summary>
    /// Yields to Unity between polls so AppKit can run its normal event loop without runModal.
    /// </summary>
    /// <param name="kind">The requested panel type.</param>
    /// <param name="directory">The starting directory.</param>
    /// <param name="name">The suggested save name.</param>
    /// <param name="extensions">The normalized file filter.</param>
    /// <param name="cancellationToken">Cancels the sheet when its owner closes.</param>
    /// <returns>The chosen path, or null on dismissal.</returns>
    private static async Task<string> SelectAsync(
        DialogKind kind,
        string directory,
        string name,
        string extensions,
        CancellationToken cancellationToken
    )
    {
        IntPtr request = RebellionBeginDialog(kind, directory, name, extensions);
        if (request == IntPtr.Zero)
            throw new IOException("No editor window is available for the file dialog.");
        try
        {
            while (true)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                if (RebellionPollDialog(request, out IntPtr path) != 0)
                    return path == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(path);
            }
        }
        finally
        {
            RebellionReleaseDialog(request);
        }
    }

    /// <summary>
    /// Attaches a sheet to the active macOS window.
    /// </summary>
    /// <param name="kind">The requested panel type.</param>
    /// <param name="directory">The starting directory.</param>
    /// <param name="name">The suggested save name.</param>
    /// <param name="extensions">The normalized file filter.</param>
    /// <returns>An owned request handle, or zero if presentation was unavailable.</returns>
    [DllImport("RebellionDialogs", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr RebellionBeginDialog(
        DialogKind kind,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string extensions
    );

    /// <summary>
    /// Reads the sheet's completion state without processing native events.
    /// </summary>
    /// <param name="request">The live request handle.</param>
    /// <param name="path">The borrowed UTF-8 selection, or zero on dismissal.</param>
    /// <returns>Nonzero when the sheet has finished.</returns>
    [DllImport("RebellionDialogs", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RebellionPollDialog(IntPtr request, out IntPtr path);

    /// <summary>
    /// Cancels an unfinished sheet and releases the request.
    /// </summary>
    /// <param name="request">The owned request handle.</param>
    [DllImport("RebellionDialogs", CallingConvention = CallingConvention.Cdecl)]
    private static extern void RebellionReleaseDialog(IntPtr request);
#else
    /// <summary>
    /// Wraps a nonempty filter in the native file dialog format.
    /// </summary>
    /// <param name="specification">The normalized file filter.</param>
    /// <returns>The native filter list.</returns>
    private static NativeFilter[] CreateFilters(string specification)
    {
        return specification.Length == 0
            ? Array.Empty<NativeFilter>()
            : new[]
            {
                new NativeFilter { Name = "Supported files", Specification = specification },
            };
    }

    /// <summary>
    /// Runs one dialog on the calling UI thread and releases all library-owned state.
    /// </summary>
    /// <param name="choose">The native selection operation.</param>
    /// <returns>The selected UTF-8 path, or null when canceled.</returns>
    private static string Select(SelectPath choose)
    {
        if (Initialize() != 1)
            throw new IOException(Marshal.PtrToStringUTF8(GetError()));
        IntPtr path = IntPtr.Zero;
        try
        {
            int result = choose(out path);
            if (result == 2)
                return null;
            if (result != 1)
                throw new IOException(Marshal.PtrToStringUTF8(GetError()));
            return Marshal.PtrToStringUTF8(path);
        }
        finally
        {
            if (path != IntPtr.Zero)
                FreePath(path);
            Quit();
        }
    }

    /// <summary>
    /// Initializes the native dialog backend on this thread.
    /// </summary>
    /// <returns>The native result code.</returns>
    [DllImport("nfd", EntryPoint = "NFD_Init", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Initialize();

    /// <summary>
    /// Releases the thread's initialized dialog backend.
    /// </summary>
    [DllImport("nfd", EntryPoint = "NFD_Quit", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Quit();

    /// <summary>
    /// Reads the native backend's last error message.
    /// </summary>
    /// <returns>The borrowed UTF-8 error string.</returns>
    [DllImport("nfd", EntryPoint = "NFD_GetError", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr GetError();

    /// <summary>
    /// Releases a selected UTF-8 path.
    /// </summary>
    /// <param name="path">The library-owned path.</param>
    [DllImport("nfd", EntryPoint = "NFD_FreePathU8", CallingConvention = CallingConvention.Cdecl)]
    private static extern void FreePath(IntPtr path);

    /// <summary>
    /// Opens the native single-file picker.
    /// </summary>
    /// <param name="path">The library-owned selected path.</param>
    /// <param name="filters">The allowed file filters.</param>
    /// <param name="filterCount">The number of filters.</param>
    /// <param name="directory">The initial directory.</param>
    /// <returns>The native result code.</returns>
    [DllImport("nfd", EntryPoint = "NFD_OpenDialogU8", CallingConvention = CallingConvention.Cdecl)]
    private static extern int OpenDialog(
        out IntPtr path,
        [In] NativeFilter[] filters,
        uint filterCount,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory
    );

    /// <summary>
    /// Opens the native folder picker.
    /// </summary>
    /// <param name="path">The library-owned selected directory.</param>
    /// <param name="directory">The initial directory.</param>
    /// <returns>The native result code.</returns>
    [DllImport("nfd", EntryPoint = "NFD_PickFolderU8", CallingConvention = CallingConvention.Cdecl)]
    private static extern int PickFolder(
        out IntPtr path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory
    );

    /// <summary>
    /// Opens the native save-file picker.
    /// </summary>
    /// <param name="path">The library-owned selected path.</param>
    /// <param name="filters">The allowed file filters.</param>
    /// <param name="filterCount">The number of filters.</param>
    /// <param name="directory">The initial directory.</param>
    /// <param name="name">The suggested filename.</param>
    /// <returns>The native result code.</returns>
    [DllImport("nfd", EntryPoint = "NFD_SaveDialogU8", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SaveDialog(
        out IntPtr path,
        [In] NativeFilter[] filters,
        uint filterCount,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name
    );
#endif
}
