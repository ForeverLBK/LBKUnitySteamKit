# LBKUnitySteamKit

通用 Unity 联机基础包（不含任何业务玩法代码）：
- Steam 生命周期管理（`SteamManager`）
- 统一本地玩家身份出口（`PlayerIdentity`）
- Steam Lobby 房间列表 / 创建 / 加入 / 邀请 / 房主状态（`LobbyManager`、`RoomInfo`）
- 本地双 Editor 联调模式（`LocalDevMode`）：独立假身份 + `UnityTransport` 本机回环，绕过 Steam Lobby 与 SDR
- 构建后自动复制 `steam_appid.txt` 的编辑器后处理

## 依赖

- `com.rlabrecque.steamworks.net`（Steamworks.NET，需包含 `steam_api64.dll`）
- `com.unity.netcode.gameobjects`（Netcode for GameObjects 1.x，本地联调使用其自带的 `UnityTransport`）
- 开发期工程根目录放置 `steam_appid.txt`（内容为当前 AppID，测试可用 `480`）；正式发布包删除该文件并使用自有 AppID。

## 安装

### 方式一：Git URL（推荐，本仓库根目录即 UPM 包）

在目标项目 `Packages/manifest.json` 的 `dependencies` 添加：

```json
"com.unitysteamkit.core": "https://github.com/ForeverLBK/LBKUnitySteamKit.git#v1.1.2"
```

- 本仓库根目录就是包根目录，不需要 `?path=`
- `#v1.0.0` 可替换为分支名或 commit；不写则跟随默认分支
- `package.json` 中已声明 `com.unity.netcode.gameobjects: 1.14.1`，UPM 会自动安装 NGO 及其依赖 `com.unity.transport`
- Steamworks.NET 不在 Unity 默认 registry，仍需在目标项目复制 `Packages/com.rlabrecque.steamworks.net`，或在 `manifest.json` 顶层用 git URL / scoped registry 声明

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
// 1) Steam 会话
var steam = gameObject.AddComponent<SteamManager>();
if (steam.InitSteam())
{
    // PlayerIdentity.LocalSteamId / PlayerIdentity.PlayerName 已写入真实身份
}

// 2) Lobby
var lobby = gameObject.AddComponent<LobbyManager>();
lobby.Initialize();
lobby.OnRoomListUpdated += rooms => { /* 展示房间列表 */ };
lobby.OnLobbyEntered += (lobbyId, isHost) => { /* 房主/成员进入房间 */ };
lobby.RefreshRoomList();
lobby.CreateRoom();
lobby.JoinRoom(someLobbyId);
lobby.OpenInviteDialog();

// 3) 本机双 Editor 调试（需要项目自己持有 NGO NetworkManager）
LocalDevMode.Enable(networkManager, port: 7777);
networkManager.StartHost();            // 实例 A
// 另一个实例：
LocalDevMode.Enable(networkManager, port: 7777);
networkManager.StartClient();          // 实例 B，连 127.0.0.1:7777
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
  它不模拟 Steam Lobby；本地调试跳过房间列表，直接连本机端口。
- `PlayerIdentity` 是唯一身份出口：业务协议、UI 从它读 `LocalSteamId` / `PlayerName`，不依赖 `SteamManager`。
- `SteamManager.ShutdownSteam()` 只回收自己写入的真实身份，不会破坏本地联调假身份。
