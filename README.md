# LBKUnitySteamKit

通用 Unity 联机基础包（不含任何业务玩法代码）：
- Steam 生命周期管理（`SteamManager`）与一键启动引导（`SteamKitRuntime.EnsureStarted()`）
- 统一本地玩家身份出口（`PlayerIdentity`）
- Steam Lobby 房间列表 / 创建 / 加入 / 邀请 / 房主状态 / 成员数（`LobbyManager`、`RoomInfo`）
- 远端玩家身份登记（`SteamPlayerRegistry`）：客户端与 Host 自动交换 SteamId/昵称（基于 NGO 命名消息，支持 2 人以上）
- 本地双 Editor 联调模式（`LocalDevMode`）：独立假身份 + `UnityTransport` 本机回环，绕过 Steam Lobby 与 SDR
- 构建后自动复制 `steam_appid.txt` 的编辑器后处理

## 依赖（重要：两个第三方包需要手动安装）

本包只会自动安装 `com.unity.netcode.gameobjects`。以下两个第三方包**不在 Unity 默认 registry**，必须单独安装，否则编译会报 `Steamworks` 或 `Netcode.Transports` 找不到：

| 包 / 程序集 | 作用 | 是否必须 | 安装方式 |
|---|---|---|---|
| `com.rlabrecque.steamworks.net`（[Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET)，含 `steam_api64.dll`） | 提供 `Steamworks` 命名空间：SteamAPI 初始化、Lobby、身份、SteamNetworkingSockets | 必须（编译 + 运行） | ① UPM 添加 Git URL：`https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net`；或 ② 复制 `NoFamilyGame/Packages/com.rlabrecque.steamworks.net` 到目标项目 `Packages/`；或 ③ manifest 顶层声明 `"com.rlabrecque.steamworks.net": "https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net"` |
| `com.community.netcode.transport.steamnetworkingsockets`（[Unity-Technologies/multiplayer-community-contributions](https://github.com/Unity-Technologies/multiplayer-community-contributions)） | 提供 `Netcode.Transports.SteamNetworkingSocketsTransport`，把 NGO 连接接到 Steam Sockets P2P | 真实 Steam 联机与导入 2D 示例时必须（示例硬引用） | ① UPM 添加 Git URL：`https://github.com/Unity-Technologies/multiplayer-community-contributions.git?path=/Transports/com.community.netcode.transport.steamnetworkingsockets`；或 ② 复制 `NoFamilyGame/Packages/com.community.netcode.transport.steamnetworkingsockets` 到目标项目 `Packages/`；或 ③ manifest 顶层声明 `"com.community.netcode.transport.steamnetworkingsockets": "https://github.com/Unity-Technologies/multiplayer-community-contributions.git?path=/Transports/com.community.netcode.transport.steamnetworkingsockets"` |
| `com.unity.netcode.gameobjects` 1.14.1 | NGO 运行时；自带 `UnityTransport` 用于本地联调 | 自动安装 | 本包 `package.json` 已声明，UPM 自动安装并带入 `com.unity.transport` |
| `steam_appid.txt` | 当前 AppID | 运行必须 | 目标项目根目录放置，内容 `480`（开发期）；正式发布删除并换自有 AppID |

> 排查：报 `The type or namespace name 'Steamworks' could not be found` 是缺 Steamworks.NET；报 `'Netcode' could not be found` 是缺社区 Steam Transport。

**Git URL 必须带 `?path=`，不要只填仓库根地址**（只填仓库根地址会报 `does not point to a valid package. No package manifest was found`）：

```text
Steamworks.NET:
https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net

Steam Transport:
https://github.com/Unity-Technologies/multiplayer-community-contributions.git?path=/Transports/com.community.netcode.transport.steamnetworkingsockets
```

在 Package Manager 点左上角 `+` → **Add package from git URL...**，把对应整行粘贴进去；或直接复制 `NoFamilyGame/Packages/` 下两个文件夹到目标项目 `Packages/`。

## 安装

### 方式一：Git URL（推荐，本仓库根目录即 UPM 包）

在目标项目 `Packages/manifest.json` 的 `dependencies` 添加：

```json
"com.unitysteamkit.core": "https://github.com/ForeverLBK/LBKUnitySteamKit.git#v1.3.7"
```

然后按上方依赖表把 Steamworks.NET、社区 Steam Transport 安装到目标项目（复制到 `Packages/`，或 Package Manager → `Add package from git URL...` 逐个填入两个 Git URL），在项目根目录放 `steam_appid.txt`。

三个依赖包的链接：

- 本包（核心）：<https://github.com/ForeverLBK/LBKUnitySteamKit>
- Steamworks.NET：<https://github.com/rlabrecque/Steamworks.NET>
- Steam Transport：<https://github.com/Unity-Technologies/multiplayer-community-contributions>

- 本仓库根目录就是包根目录，不需要 `?path=`
- `#v1.3.7` 可替换为分支名或 commit；不写则跟随默认分支
- `package.json` 中已声明 `com.unity.netcode.gameobjects: 1.14.1`，UPM 会自动安装 NGO 及其依赖 `com.unity.transport`

### 方式二：本地 UPM 包

复制整个仓库目录到目标项目 `Packages/` 同级位置，在 `Packages/manifest.json` 添加：
`"com.unitysteamkit.core": "file:../LBKUnitySteamKit"`

### 方式三：.unitypackage

导入附带的 `UnitySteamKit-1.0.0.unitypackage`，脚本位于 `Assets/UnitySteamKit/`。
注意：`.unitypackage` 导入不解析 `package.json`，所有依赖需手动安装。

## 配置

启动前（例如入口脚本的 `Awake`）覆盖需要的 `SteamKitConfig` 静态字段：

```csharp
SteamKitConfig.AppId = 480;
SteamKitConfig.MaxLobbyPlayers = 4;
SteamKitConfig.LobbyGameValue = "MyGame";   // 房间列表过滤用，避免不同游戏互相串房
SteamKitConfig.LobbyVersionValue = "1";
SteamKitConfig.LocalDevPort = 7777;
SteamKitConfig.RoomNameSuffix = "的房间";
```

## 最小用法

```csharp
// 1) 一键创建 SteamManager + LobbyManager 并初始化 Steam（幂等，可重试）
bool steamReady = SteamKitRuntime.EnsureStarted();
var steam = SteamKitRuntime.Steam;
var lobby = SteamKitRuntime.Lobby;
// steamReady == true 时 PlayerIdentity.LocalSteamId / PlayerName 已是真实身份

// 2) Lobby
lobby.OnRoomListUpdated += rooms => { /* 展示房间列表 */ };
lobby.OnLobbyEntered += (lobbyId, isHost) => { /* 房主/成员进入房间 */ };
lobby.RefreshRoomList();
lobby.CreateRoom();
lobby.JoinRoom(someLobbyId);
lobby.OpenInviteDialog();
int members = lobby.MemberCount; // 当前房间人数
lobby.SetLobbyState(SteamKitConfig.LobbyStatePlaying); // playing 不可加入
lobby.SetLobbyState(SteamKitConfig.LobbyStateWaiting); // waiting 恢复可加入

// 3) 本机双 Editor 调试（需要项目自己持有 NGO NetworkManager）
LocalDevMode.Enable(networkManager, port: 7777);
networkManager.StartHost();            // 实例 A
// 另一个实例：
LocalDevMode.Enable(networkManager, port: 7777);
networkManager.StartClient();          // 实例 B，连 127.0.0.1:7777

// 4) 远端玩家身份登记（StartHost/StartClient 成功后 Attach，会话结束 Detach）
SteamPlayerRegistry.Instance.Attach(networkManager);
SteamPlayerRegistry.Instance.OnPlayerJoined += info =>
    Debug.Log($"加入：clientId={info.ClientId}, steamId={info.SteamId}, name={info.Name}");
SteamPlayerRegistry.Instance.OnPlayerLeft += info => { /* 离开 */ };
SteamPlayerInfo hostInfo = SteamPlayerRegistry.Instance.HostPlayer;
SteamPlayerInfo who = SteamPlayerRegistry.Instance.GetPlayer(clientId);
SteamPlayerRegistry.Instance.Detach();
```

真实 Steam 模式下，业务层自行把 `NetworkConfig.NetworkTransport` 设回
`SteamNetworkingSocketsTransport` 并调用 NGO 的 `StartHost/StartClient`；
本地模式只需在连接前调用 `LocalDevMode.EnsureTransport(networkManager)`。

## 2D 示例工程（Samples）

在 Unity Package Manager 选中 `LBKUnitySteamKit` → **Samples** → 导入 **2D Demo (Rooms + A/D Movement)**，打开 `Demo2D.unity`：

- 搜索房间 / 创建房间 / 加入房间（Steam Lobby）
- 本地双 Editor 联调按钮（Create Local Host / Join Local Client，不需要第二个 Steam 账号）
- 场景：一个平台 + `Rigidbody2D` 本地玩家，A/D 左右移动；其他玩家进入后自动创建方块代理并同步位置
- 示例硬依赖 `com.community.netcode.transport.steamnetworkingsockets`（与 Steamworks.NET 一起复制到 `Packages/`）；详细步骤见 `Samples~/Demo2D/README.md`

## 说明

- `LocalDevMode` 只做两件事：生成独立 MockSteamId 写入 `PlayerIdentity`，以及把 NGO 传输切到 `127.0.0.1`。
  它不模拟 Steam Lobby；本地调试跳过房间列表，直接连本机端口。退出联调 `Disable()` 时会自动恢复仍有效的 Steam 真实身份。
- `PlayerIdentity` 是唯一身份出口：业务协议、UI 从它读 `LocalSteamId` / `PlayerName`，不依赖 `SteamManager`。
- `SteamPlayerRegistry` 只负责 clientId ↔ SteamId/昵称 的登记与加入/离开事件，不包含 RPC/同步/生成等业务网络层；本地联调假身份同样适用。
- `SteamManager.ShutdownSteam()` 只回收自己写入的真实身份，不会破坏本地联调假身份。
