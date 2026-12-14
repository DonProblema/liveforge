#nullable enable
#pragma warning disable CA1822, CA1710, CA1708, CA1031, CA1001, CA1716, CA1720 // Unity's API naming, not ours.

// The few Unity 6 APIs the package's Unity layer and sample use, with their documented signatures and no behaviour.
// They let CI compile that code as Unity would (C# 9, .NET Standard 2.1) without a Unity editor. A Unity API the
// package starts using must be added here; the real check remains importing the package into Unity.
using System;
using System.Collections.Generic;
using System.Threading;
namespace UnityEngine
{
    public class Object { }
    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { public CancellationToken destroyCancellationToken => default; }
    public static class Time { public static double realtimeSinceStartupAsDouble => 0; }
    public static class PlayerPrefs
    {
        public static bool HasKey(string key) => false;
        public static string GetString(string key) => "";
        public static void SetString(string key, string value) { }
        public static void DeleteKey(string key) { }
        public static void Save() { }
    }
    public static class Debug { public static void Log(object m) { } public static void LogWarning(object m) { } public static void LogError(object m) { } }
    public static class Random { public static int Range(int min, int max) => min; }
    public class AsyncOperation { public event Action<AsyncOperation>? completed; void Touch() => completed?.Invoke(this); }
    public class Awaitable
    {
        public static Awaitable NextFrameAsync(CancellationToken cancellationToken = default) => new Awaitable();
        public static Awaitable WaitForSecondsAsync(float seconds, CancellationToken cancellationToken = default) => new Awaitable();
        public Awaiter GetAwaiter() => new Awaiter();
        public struct Awaiter : System.Runtime.CompilerServices.INotifyCompletion
        {
            public bool IsCompleted => true;
            public void OnCompleted(Action continuation) => continuation();
            public void GetResult() { }
        }
    }
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public sealed class ContextMenu : Attribute { public ContextMenu(string name) { } }
}
namespace UnityEngine.Networking
{
    public class DownloadHandler { public string text => ""; }
    public sealed class DownloadHandlerBuffer : DownloadHandler { }
    public class UploadHandler { public string contentType { get; set; } = ""; }
    public sealed class UploadHandlerRaw : UploadHandler { public UploadHandlerRaw(byte[] data) { } }
    public sealed class UnityWebRequestAsyncOperation : AsyncOperation { }
    public sealed class UnityWebRequest : IDisposable
    {
        public enum Result { InProgress, Success, ConnectionError, ProtocolError, DataProcessingError }
        public UnityWebRequest(Uri uri, string method) { }
        public DownloadHandler downloadHandler { get; set; } = new DownloadHandlerBuffer();
        public UploadHandler? uploadHandler { get; set; }
        public int timeout { get; set; }
        public Result result => Result.Success;
        public string? error => null;
        public long responseCode => 200;
        public void SetRequestHeader(string name, string value) { }
        public UnityWebRequestAsyncOperation SendWebRequest() => new UnityWebRequestAsyncOperation();
        public Dictionary<string, string>? GetResponseHeaders() => null;
        public void Abort() { }
        public void Dispose() { }
    }
}
namespace AOT { [AttributeUsage(AttributeTargets.Method)] public sealed class MonoPInvokeCallbackAttribute : Attribute { public MonoPInvokeCallbackAttribute(Type type) { } } }
