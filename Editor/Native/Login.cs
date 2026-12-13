#nullable enable

using System;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Libooth.Editor.Booth;
using UnityEditor;

namespace Libooth.Editor.Native
{
    public static class Login
    {
        public static bool IsInProgress => _completion != null;

        public static event Action? StateChanged;

        private static readonly Bindings.LoginCallback LoginCallbackDelegate =
            OnLoginResultReceived;

        private static TaskCompletionSource<string?>? _completion;

        public static async Task<string?> LoginAsync()
        {
            if (IsInProgress)
            {
                throw new InvalidOperationException(
                    "A login operation is already in progress.");
            }

            var completion = new TaskCompletionSource<string?>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _completion = completion;
            EditorApplication.LockReloadAssemblies();

            try
            {
                StateChanged?.Invoke();

                if (Bindings.OpenLoginWindow(LoginCallbackDelegate)
                    != Bindings.Success)
                {
                    throw new InvalidOperationException(
                        "The login window could not be opened.");
                }

                return await completion.Task;
            }
            finally
            {
                _completion = null;
                EditorApplication.UnlockReloadAssemblies();

                StateChanged?.Invoke();
            }
        }

        private static void OnLoginResultReceived(
            int result,
            int count,
            IntPtr origins,
            IntPtr headers)
        {
            if (_completion is not { } completion)
            {
                return;
            }

            try
            {
                if (result == Bindings.Cancelled)
                {
                    completion.TrySetResult(null);
                    return;
                }

                if (result != Bindings.Success)
                {
                    throw new InvalidOperationException(
                        "The login operation failed.");
                }

                if (count <= 0 ||
                    origins == IntPtr.Zero ||
                    headers == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        "The login operation returned no cookies.");
                }

                var cookies = new (Uri origins, string Header)[count];

                for (var i = 0; i < count; i++)
                {
                    var origin = Marshal.PtrToStringUTF8(
                                     Marshal.ReadIntPtr(origins, i * IntPtr.Size))
                                 ?? throw new InvalidOperationException(
                                     "The cookie origin is missing.");

                    var header = Marshal.PtrToStringUTF8(
                                     Marshal.ReadIntPtr(headers, i * IntPtr.Size))
                                 ?? throw new InvalidOperationException(
                                     "The cookie header is missing.");

                    cookies[i] = (new Uri(origin), header);
                }

                EditorApplication.delayCall += () =>
                {
                    _ = SaveLoginAsync(cookies, completion);
                };
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }

        private static async Task SaveLoginAsync(
            (Uri Origin, string Header)[] cookies,
            TaskCompletionSource<string?> completion)
        {
            try
            {
                var cookieContainer = new CookieContainer(
                    int.MaxValue,
                    int.MaxValue,
                    int.MaxValue);

                foreach (var (origin, header) in cookies)
                {
                    cookieContainer.SetCookies(origin, header);
                }

                using var httpClient = new HttpClient(new HttpClientHandler
                {
                    CookieContainer = cookieContainer
                });
                
                var client = new BoothClient(httpClient);
                var user = await client.GetCurrentUserAsync();
                
                await LoginStore.Local.SetLoginAsync(user.Id, cookies);
                
                completion.TrySetResult(user.Id);
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }
    }
}