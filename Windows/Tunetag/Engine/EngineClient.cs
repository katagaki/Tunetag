using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tunetag.Engine;

public sealed class EngineResult
{
    public bool Ok;
    public string? Error;
    public JsonElement Result;
    public byte[]? Payload;
}

/// The Swift tag engine (TunetagCore.dll, built from Prelude/Sources/PreludeBridge), driven with JSON requests.
/// Requests keep no state between them, so a few run at once, off the interface's thread.
public sealed class EngineClient
{
    const string Library = "TunetagCore";

    [DllImport(Library)]
    static extern unsafe int tunetag_call(byte* request, int requestLength, byte* input, int inputLength,
                                   out IntPtr response, out int responseLength, out IntPtr payload, out int payloadLength);

    [DllImport(Library)]
    static extern void tunetag_free(IntPtr pointer);

    public static readonly EngineClient Shared = new();

    readonly SemaphoreSlim gate = new(4);

    public async Task<EngineResult> Call(string command, JsonObject? arguments = null, byte[]? payload = null)
    {
        var request = arguments ?? new JsonObject();
        request["cmd"] = command;
        var json = Encoding.UTF8.GetBytes(request.ToJsonString());
        await gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                try
                {
                    return Invoke(json, payload);
                }
                catch (Exception error)
                {
                    return new EngineResult { Ok = false, Error = error.Message };
                }
            });
        }
        finally
        {
            gate.Release();
        }
    }

    static unsafe EngineResult Invoke(byte[] request, byte[]? payload)
    {
        IntPtr responsePointer, payloadPointer;
        int responseLength, payloadLength;
        fixed (byte* requestPointer = request)
        fixed (byte* inputPointer = payload)
        {
            tunetag_call(requestPointer, request.Length, inputPointer, payload?.Length ?? 0,
                         out responsePointer, out responseLength, out payloadPointer, out payloadLength);
        }
        try
        {
            var response = new byte[responseLength];
            Marshal.Copy(responsePointer, response, 0, responseLength);
            using var document = JsonDocument.Parse(response);
            var root = document.RootElement;
            var result = new EngineResult { Ok = root.GetProperty("ok").GetBoolean() };
            if (root.TryGetProperty("error", out var error)) result.Error = error.GetString();
            if (root.TryGetProperty("result", out var value)) result.Result = value.Clone();
            if (payloadLength > 0)
            {
                result.Payload = new byte[payloadLength];
                Marshal.Copy(payloadPointer, result.Payload, 0, payloadLength);
            }
            return result;
        }
        finally
        {
            tunetag_free(responsePointer);
            tunetag_free(payloadPointer);
        }
    }
}
