#nullable enable

#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX
using System;
using System.Runtime.InteropServices;

namespace Libooth.Editor.Native
{
    internal static class Bindings
    {
        internal const int Success = 0;
        internal const int Cancelled = 1;
        internal const int Error = -1;

        internal const int SecretKeySize = 32;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void LoginCallback(
            int result,
            int count,
            IntPtr origins,
            IntPtr cookies);

        [DllImport(
            "LiboothNative",
            EntryPoint = "get_secret_key",
            CallingConvention = CallingConvention.Cdecl)]
        internal static extern int GetSecretKey(
            [Out] byte[] buffer,
            int bufferSize);

        [DllImport(
            "LiboothNative",
            EntryPoint = "open_login_window",
            CallingConvention = CallingConvention.Cdecl)]
        internal static extern int OpenLoginWindow(LoginCallback callback);
    }
}
#endif