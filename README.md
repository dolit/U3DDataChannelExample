# 云应用 Unity 通信插件使用示例

这个是 **U3D应用进程**连接本机云流服务的示例。使用前确保**应用配置->高级设置->交互设置->通信插件**是开启状态。

示例场景 `Assets/Scenes/SampleScene.unity` 的 Main Camera 上挂了这些脚本：

| 脚本 | 路径 | 作用 |
| --- | --- | --- |
| `DLCADataChannel` | `/inner/data_channel` | 和访问端之间透传自定义文本 |
| `DLCAMicorphoneChannel` | `/pull_mic` | 接收访问端麦克风 PCM |
| `DLCAAppEventChannel` | `/inner/app_event` | 接收用户上线、下线 |

把应用在云流里跑起来后看 Player.log，或画面上从上到下的三块文字：自定义文本、麦克风、用户事件。

## 用户事件通道

应用启动后才会连上这条通道。用户可能已经登录，所以服务端会做两件事：

1. 连接建立前产生、还没发出去的上线/下线，按原来的顺序补发，`replay` 为 `true`。
2. 当前仍在线、但补发队列里没有对应上线记录的用户（例如应用重启前事件已经发给过上一条连接，或队列溢出把旧记录丢掉了），再补一条 `user_online`，同样 `replay` 为 `true`。

补发消息的 `replay` 为 `true`，随后的实时事件 `replay` 为 `false`。

同一时刻服务端只保留最后一条 `/inner/app_event` 连接。断线后示例脚本每 2 秒重连。新连接会先清空本地在线表，再按补发和后续事件重建。请把 `user_online` 当成按 `uid` 覆盖，把 `user_offline` 当成移除，不要按次数累加。

### 连接

```
ws://127.0.0.1:{DLCAPort}/inner/app_event
```

服务端只推送文本 JSON，应用不需要先发任何消息。

### 消息

上线：

```json
{
  "type": "user_online",
  "seq": 1,
  "time_ms": 1730000000000,
  "session_count": 1,
  "replay": true,
  "user": {
    "uid": "用户标识",
    "session_id": "会话标识",
    "real_ip": "1.2.3.4",
    "platform": "kWin32",
    "privilege": "main",
    "main_control": true,
    "connect_time": 1730000000
  }
}
```

下线字段相同，`type` 为 `user_offline`。`session_count` 是这条事件发生时的在线会话数。`connect_time` 是会话创建时间，Unix 秒。

`seq` 在服务端单调递增，可以用来排序。

`privilege`：

| 值 | 含义 |
| --- | --- |
| `main` | 主控 |
| `view_only` | 旁观 |
| `view_only_queuing` | 旁观排队中 |

`platform`：`kWin32`、`kAndroid`、`kWebrtc`、`kWeb`、`kIos`、`kMac`、`kVR`。

### 在自己的脚本里收事件

`DLCAAppEventChannel` 已经挂在示例场景里。其他脚本可以订阅：

```csharp
void Start()
{
    DLCAAppEventChannel.Instance.MessageReceived += OnUserEvent;
}

void OnUserEvent(AppEventMessage msg)
{
    if (msg.type == "user_online" && msg.user != null)
        Debug.Log(msg.user.uid + " online, replay=" + msg.replay);
    else if (msg.type == "user_offline" && msg.user != null)
        Debug.Log(msg.user.uid + " offline");
}
```

`IsOnline` / `OnlineCount` 按 `uid` 维护当前在线用户。新连接会先清空这张表，再按补发和后续事件重建。

画面上的用户事件写在 `Canvas/EventPanel/EventText`。没有这块文字时，脚本会按同样的位置补一块。
