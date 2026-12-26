using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if NET
using System.Text.Json;
#else
using System.Web.Script.Serialization;
#endif

namespace StreamDeckCurrentChar
{
    /// <summary>
    /// Minimal zero-dependency Elgato Stream Deck SDK v2 WebSocket client.
    /// Supports Keypad action instances, setImage (SVG data URI), and per-instance settings.
    /// </summary>
    public sealed class StreamDeckClient : IDisposable
    {
        private readonly int _port;
        private readonly string _pluginUuid;
        private readonly string _registerEvent;
        private readonly ClientWebSocket _ws = new ClientWebSocket();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<string, PluginSettings> _contexts = new ConcurrentDictionary<string, PluginSettings>();

        private CharDisplayState _latestState = CharDisplayState.Empty(false, CharSource.None);
        private CancellationTokenSource _cts;

        public StreamDeckClient(int port, string pluginUuid, string registerEvent)
        {
            _port = port;
            _pluginUuid = pluginUuid;
            _registerEvent = registerEvent;
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var uri = new Uri("ws://127.0.0.1:" + _port);
            await _ws.ConnectAsync(uri, _cts.Token).ConfigureAwait(false);

            string registerPayload = "{\"event\":\"" + EscapeJson(_registerEvent)
                + "\",\"uuid\":\"" + EscapeJson(_pluginUuid) + "\"}";
            await SendRawAsync(registerPayload, _cts.Token).ConfigureAwait(false);

            await ReceiveLoopAsync(_cts.Token).ConfigureAwait(false);
        }

        public void PublishState(CharDisplayState state)
        {
            if (state == null) return;
            _latestState = state;

            foreach (KeyValuePair<string, PluginSettings> entry in _contexts)
            {
                string context = entry.Key;
                PluginSettings settings = entry.Value;
                Task unused = SendImageAsync(context, state, settings);
            }
        }

        public void Dispose()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
            _ws.Dispose();
            _sendLock.Dispose();
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            byte[] buffer = new byte[8192];
            while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                using (var ms = new MemoryStream())
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            return;
                        }
                        if (result.Count > 0)
                        {
                            ms.Write(buffer, 0, result.Count);
                        }
                    } while (!result.EndOfMessage);

                    string json = Encoding.UTF8.GetString(ms.ToArray());
                    HandleIncomingMessage(json);
                }
            }
        }

        private void HandleIncomingMessage(string json)
        {
            if (string.IsNullOrEmpty(json)) return;

            try
            {
                string eventName;
                string context;
                PluginSettings parsedSettings;
                ParseStreamDeckEvent(json, out eventName, out context, out parsedSettings);

                if (string.IsNullOrEmpty(eventName) || string.IsNullOrEmpty(context))
                {
                    return;
                }

                if (eventName == "willAppear")
                {
                    PluginSettings settings = parsedSettings ?? new PluginSettings();
                    _contexts[context] = settings;
                    Task unused = SendImageAsync(context, _latestState, settings);
                }
                else if (eventName == "willDisappear")
                {
                    PluginSettings removed;
                    _contexts.TryRemove(context, out removed);
                }
                else if (eventName == "didReceiveSettings")
                {
                    PluginSettings settings = parsedSettings ?? new PluginSettings();
                    _contexts[context] = settings;
                    Task unused = SendImageAsync(context, _latestState, settings);
                }
            }
            catch
            {
                // Ignore malformed messages from host.
            }
        }

        private async Task SendImageAsync(string context, CharDisplayState state, PluginSettings settings)
        {
            if (_ws.State != WebSocketState.Open || _cts == null || _cts.IsCancellationRequested)
            {
                return;
            }

            string dataUri = SvgKeyRenderer.RenderDataUri(state, settings);
            string payload = "{\"event\":\"setImage\",\"context\":\"" + EscapeJson(context)
                + "\",\"payload\":{\"image\":\"" + dataUri + "\",\"target\":0}}";

            try
            {
                await SendRawAsync(payload, _cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Socket may close during shutdown.
            }
        }

        private async Task SendRawAsync(string json, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_ws.State == WebSocketState.Open)
                {
                    await _ws.SendAsync(
                        new ArraySegment<byte>(bytes),
                        WebSocketMessageType.Text,
                        true,
                        ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

#if NET
        private static void ParseStreamDeckEvent(
            string json,
            out string eventName,
            out string context,
            out PluginSettings settings)
        {
            eventName = null;
            context = null;
            settings = null;

            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                JsonElement root = doc.RootElement;
                JsonElement prop;
                if (root.TryGetProperty("event", out prop)) eventName = prop.GetString();
                if (root.TryGetProperty("context", out prop)) context = prop.GetString();

                JsonElement payload;
                JsonElement settingsEl;
                if (root.TryGetProperty("payload", out payload)
                    && payload.TryGetProperty("settings", out settingsEl)
                    && settingsEl.ValueKind == JsonValueKind.Object)
                {
                    var s = new PluginSettings();
                    if (settingsEl.TryGetProperty("showModeBadge", out prop) && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
                        s.ShowModeBadge = prop.GetBoolean();
                    if (settingsEl.TryGetProperty("showSourceDot", out prop) && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
                        s.ShowSourceDot = prop.GetBoolean();
                    int ms;
                    if (settingsEl.TryGetProperty("clearAfterMs", out prop) && prop.TryGetInt32(out ms))
                        s.ClearAfterMs = Math.Max(0, ms);
                    settings = s;
                }
            }
        }
#else
        private static void ParseStreamDeckEvent(
            string json,
            out string eventName,
            out string context,
            out PluginSettings settings)
        {
            eventName = null;
            context = null;
            settings = null;

            var serializer = new JavaScriptSerializer();
            var root = serializer.Deserialize<Dictionary<string, object>>(json);
            if (root == null) return;

            object val;
            if (root.TryGetValue("event", out val)) eventName = val as string;
            if (root.TryGetValue("context", out val)) context = val as string;

            object payloadObj;
            if (root.TryGetValue("payload", out payloadObj))
            {
                var payload = payloadObj as Dictionary<string, object>;
                object settingsObj;
                if (payload != null && payload.TryGetValue("settings", out settingsObj))
                {
                    var dict = settingsObj as Dictionary<string, object>;
                    if (dict != null)
                    {
                        var s = new PluginSettings();
                        object flag;
                        if (dict.TryGetValue("showModeBadge", out flag) && flag is bool)
                            s.ShowModeBadge = (bool)flag;
                        if (dict.TryGetValue("showSourceDot", out flag) && flag is bool)
                            s.ShowSourceDot = (bool)flag;
                        if (dict.TryGetValue("clearAfterMs", out flag))
                        {
                            int ms;
                            if (int.TryParse(Convert.ToString(flag), out ms))
                                s.ClearAfterMs = Math.Max(0, ms);
                        }
                        settings = s;
                    }
                }
            }
        }
#endif
    }
}
