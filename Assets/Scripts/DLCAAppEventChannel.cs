using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NativeWebSocket;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 云流用户事件通道示例。
/// 连接 ws://127.0.0.1:{DLCAPort}/inner/app_event，接收用户上线、下线。
/// 应用晚于用户启动时，服务端会先补发尚未投递的事件，再补齐当前仍在线的用户。
/// </summary>
public class DLCAAppEventChannel : MonoBehaviour
{
    public static DLCAAppEventChannel Instance { get; private set; }

    /// <summary>
    /// 每条事件在主线程回调。user_online / user_offline。
    /// </summary>
    public event Action<AppEventMessage> MessageReceived;

    const int ReconnectDelayMs = 2000;
    const int MaxEventLines = 8;

    WebSocket websocket;
    bool destroyed;
    bool connected;
    bool appliedConnected;
    bool hasAppliedConnected;

    int openSeq;
    int handledOpenSeq;
    readonly Dictionary<string, UserSessionInfo> online = new Dictionary<string, UserSessionInfo>();
    readonly List<string> eventLines = new List<string>();

    Text eventText;
    string statusLine = "正在连接用户事件通道...";

    public int OnlineCount
    {
        get { return online.Count; }
    }

    public bool IsOnline(string uid)
    {
        return !string.IsNullOrEmpty(uid) && online.ContainsKey(uid);
    }

    void Awake()
    {
        Instance = this;
    }

    async void Start()
    {
        EnsureEventText();

        int port = DLCADataChannel.GetPort();
        if (port <= 0)
        {
            statusLine = "未读到 -DLCAPort，事件通道未连接";
            Debug.Log("DLCAAppEventChannel parse port failed. please check -DLCAPort from the cloud stream launch args.");
            RebuildText();
            return;
        }

        string address = "ws://127.0.0.1:" + port + "/inner/app_event";
        statusLine = "正在连接 " + address;
        RebuildText();
        Debug.Log("DLCAAppEventChannel connecting " + address);

        while (!destroyed)
        {
            try
            {
                await ConnectOnce(address);
            }
            catch (Exception e)
            {
                Debug.LogWarning("DLCAAppEventChannel connect error: " + e.Message);
            }

            if (destroyed)
                break;

            connected = false;
            await Task.Delay(ReconnectDelayMs);
        }
    }

    async Task ConnectOnce(string address)
    {
        var ws = new WebSocket(address);
        ws.OnOpen += () =>
        {
            connected = true;
            Interlocked.Increment(ref openSeq);
            Debug.Log("DLCAAppEventChannel connection open");
        };
        ws.OnError += (e) =>
        {
            connected = false;
            Debug.Log("DLCAAppEventChannel error: " + e);
        };
        ws.OnClose += (e) =>
        {
            connected = false;
            Debug.Log("DLCAAppEventChannel connection closed: " + e);
        };
        ws.OnMessage += OnWsMessage;

        websocket = ws;
        await ws.Connect();
        connected = false;
    }

    void OnDestroy()
    {
        destroyed = true;
        if (Instance == this)
            Instance = null;
        if (websocket != null)
        {
            try
            {
                websocket.CancelConnection();
            }
            catch (Exception)
            {
            }
        }
    }

    void Update()
    {
        ApplyConnectionFlag();
        EnsureSync();

#if !UNITY_WEBGL || UNITY_EDITOR
        if (websocket != null)
            websocket.DispatchMessageQueue();
#endif
    }

    void ApplyConnectionFlag()
    {
        if (hasAppliedConnected && appliedConnected == connected)
            return;
        hasAppliedConnected = true;
        appliedConnected = connected;
        if (!connected)
            statusLine = "用户事件通道未连接，稍后重试";
        RebuildText();
    }

    void EnsureSync()
    {
        int seq = Volatile.Read(ref openSeq);
        if (seq == handledOpenSeq)
            return;
        handledOpenSeq = seq;
        online.Clear();
        statusLine = "用户事件通道已连接";
        RebuildText();
    }

    void OnWsMessage(byte[] bytes)
    {
        EnsureSync();
        string text = Encoding.UTF8.GetString(bytes);
        Debug.Log("DLCAAppEventChannel recv: " + text);

        AppEventMessage msg = JsonUtility.FromJson<AppEventMessage>(text);
        if (msg == null || string.IsNullOrEmpty(msg.type))
        {
            Debug.LogWarning("DLCAAppEventChannel ignore unrecognized message");
            return;
        }

        HandleMessage(msg);
        if (MessageReceived != null)
            MessageReceived(msg);
    }

    void HandleMessage(AppEventMessage msg)
    {
        string uid = msg.user != null ? msg.user.uid : null;
        switch (msg.type)
        {
            case "user_online":
                if (string.IsNullOrEmpty(uid))
                    break;
                online[uid] = msg.user;
                AddLine((msg.replay ? "[补发] " : "") + "上线 " + uid + " " + msg.user.platform + " " + msg.user.privilege);
                break;
            case "user_offline":
                if (!string.IsNullOrEmpty(uid))
                    online.Remove(uid);
                AddLine((msg.replay ? "[补发] " : "") + "下线 " + (uid ?? ""));
                break;
            default:
                AddLine("事件 " + msg.type);
                break;
        }
        RebuildText();
    }

    void AddLine(string line)
    {
        eventLines.Add(line);
        if (eventLines.Count > MaxEventLines)
            eventLines.RemoveAt(0);
    }

    void EnsureEventText()
    {
        GameObject existing = GameObject.Find("Canvas/EventPanel/EventText");
        if (existing != null)
            eventText = existing.GetComponent<Text>();
        if (eventText != null)
            return;

        GameObject canvas = GameObject.Find("Canvas");
        if (canvas == null)
            return;

        var panel = new GameObject("EventPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        var panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 0.06f);
        panelRect.anchorMax = new Vector2(1f, 0.66f);
        panelRect.offsetMin = new Vector2(64f, 12f);
        panelRect.offsetMax = new Vector2(-64f, -12f);
        var image = panel.GetComponent<Image>();
        image.color = new Color(0.97f, 0.98f, 0.99f, 0.94f);
        image.raycastTarget = false;

        var go = new GameObject("EventText", typeof(RectTransform));
        go.transform.SetParent(panel.transform, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(20f, 14f);
        rect.offsetMax = new Vector2(-20f, -14f);

        eventText = go.AddComponent<Text>();
        eventText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (eventText.font == null)
            eventText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        eventText.fontSize = 30;
        eventText.color = new Color(0.2f, 0.2f, 0.2f, 1f);
        eventText.alignment = TextAnchor.UpperLeft;
        eventText.horizontalOverflow = HorizontalWrapMode.Wrap;
        eventText.verticalOverflow = VerticalWrapMode.Truncate;
        eventText.raycastTarget = false;
    }

    void RebuildText()
    {
        if (eventText == null)
            return;

        var sb = new StringBuilder();
        sb.AppendLine(statusLine);
        sb.Append("在线 ").Append(online.Count);
        if (online.Count > 0)
        {
            sb.Append("：");
            bool first = true;
            foreach (var uid in online.Keys)
            {
                if (!first)
                    sb.Append(", ");
                first = false;
                sb.Append(uid);
            }
        }
        sb.AppendLine();
        for (int i = 0; i < eventLines.Count; i++)
            sb.AppendLine(eventLines[i]);
        eventText.text = sb.ToString();
    }
}

[Serializable]
public class UserSessionInfo
{
    public string uid;
    public string session_id;
    public string real_ip;
    public string platform;
    public string privilege;
    public bool main_control;
    public long connect_time;
}

[Serializable]
public class AppEventMessage
{
    public string type;
    public long seq;
    public long time_ms;
    public int session_count;
    public bool replay;
    public UserSessionInfo user;
}
