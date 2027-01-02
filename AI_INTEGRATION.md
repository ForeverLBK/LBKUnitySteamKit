# Unity Steam Kit — AI 接入说明（给另一个项目的 AI Agent）

本文件用于引导在**另一个纯净 Unity 项目**中导入并验证本工具包。请按步骤执行，不要改包内源码；若发现包缺陷，记录证据后反馈，而不是就地魔改。

## 1. 这是什么

`UnitySteamKit` 是一套通用联机基础包（不含业务玩法、UI、计分）：

| 文件（Assets/UnitySteamKit 或包内） | 作用 |
|---|---|
| `Runtime/SteamKitConfig.cs` | 全局配置（静态字段，启动前覆盖） |
| `Runtime/SteamKitRuntime.cs` | 启动引导：`EnsureStarted()` 幂等创建宿主并挂 `SteamManager`+`LobbyManager`，初始化 Lobby 并调用 `SteamAPI.Init`，暴露 `Steam`/`Lobby` |
| `Runtime/SteamManager.cs` | Steam 初始化 / RunCallbacks / Shutdown，写真实身份到 PlayerIdentity；`RestoreIdentity()` 恢复真实身份 |
| `Runtime/PlayerIdentity.cs` | 本地玩家身份唯一出口（`LocalSteamId` / `PlayerName`） |
| `Runtime/LobbyManager.cs` + `RoomInfo` | Steam Lobby：房间列表、创建、加入、离开、邀请、状态（`SetLobbyState` 同步可加入性）、成员数（`MemberCount`）、`GetHostSteamId` |
| `Runtime/SteamPlayerRegistry.cs` + `SteamPlayerInfo` | 远端玩家身份登记：Attach(NetworkManager) 后自动交换 clientId↔SteamId/昵称、广播加入/离开，提供 `GetPlayer(clientId)`/`OnPlayerJoined`/`OnPlayerLeft` |
| `Runtime/LocalDevMode.cs` | 本地调联：生成 MockSteamId + 把 NGO `NetworkManager` 传输切到 `UnityTransport` 127.0.0.1；`Disable()` 恢复真实 Steam 身份 |
| `Editor/SteamDevBuildPostprocessor.cs` | 构建后复制项目根目录 `steam_appid.txt` 到构建目录 |
| `README.md` | 人类向使用说明 |

命名空间：`UnitySteamKit`。程序集：`UnitySteamKit.Runtime`、`UnitySteamKit.Editor`。
当前版本：`1.3.9`（`SteamManager` 每秒检查并在变化时打印 `[Steam] RelayStatus ...`，用于排查 SDR/P2P rendezvous 超时；1.3.8 起 `InitSteam` 成功后调用 `SteamNetworkingUtils.InitRelayNetworkAccess()`；1.3.7 起新增 `SteamKitRuntime`、`SteamPlayerRegistry`，修复 `SetLobbyState` 切回 waiting 不可加入、`LocalDevMode.Disable` 不恢复 Steam 身份）。

## 2. 必须满足的依赖

目标项目必须已有：

1. **Unity 2021.3+**（验证用 2022.3.62f1）。
2. **Steamworks.NET**（包名 `com.rlabrecque.steamworks.net`，含 `steam_api64.dll`）
3. **Netcode for GameObjects 1.x**（`com.unity.netcode.gameobjects`，会带入 `com.unity.transport`）
4. **Steam 传输包**（真实 Steam P2P 必需；导入 `Samples~/Demo2D` 时也因示例硬引用而必需）：`com.community.netcode.transport.steamnetworkingsockets`
5. 项目根目录 `steam_appid.txt`，内容 `480`（开发期用 Valve 公共测试 AppID；正式发布删除并用自有 AppID）。

快速获取依赖：

- Steamworks.NET：<https://github.com/rlabrecque/Steamworks.NET>（UPM Git URL：`https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net`）
- 社区 Steam Transport：<https://github.com/Unity-Technologies/multiplayer-community-contributions>（UPM Git URL：`https://github.com/Unity-Technologies/multiplayer-community-contributions.git?path=/Transports/com.community.netcode.transport.steamnetworkingsockets`）
- 离线时可从 `NoFamilyGame/Packages/` 复制对应两个文件夹到目标项目 `Packages/`
- 注意 Git URL 必须保留 `?path=`；只填仓库根地址会报 `does not point to a valid package. No package manifest was found`
- 或在 `Packages/manifest.json` 中确保有 `"com.unity.netcode.gameobjects": "1.14.1"`

> 真实 Steam 联机需要本机已启动并登录 Steam 客户端；本地联调模式不依赖 Steam 客户端登录，但**编译**仍需要 Steamworks.NET 程序集。

## 3. 导入本包

方式 A（推荐给纯净项目）：把 `UnitySteamKit-1.0.0.unitypackage` 放入目标项目的 `Assets` 外任意位置，用 Unity 菜单 `Assets > Import Package > Custom Package...` 导入，脚本位于 `Assets/UnitySteamKit/`。

方式 B（UPM 本地包）：把 `SteamKit` 文件夹复制到目标项目根的 `SteamKit/`，在 `Packages/manifest.json` 的 `dependencies` 加：

```json
"com.unitysteamkit.core": "file:../SteamKit"
```

导入后先确认 Console 无编译错误。若报 `NetworkEndPoint` 缺失，说明 `UnitySteamKit.Runtime.asmdef` 缺少 `Unity.Networking.Transport` 引用（正常版本已包含）。

## 4. 配置

在启动早期（如引导脚本 `Awake`）设置：

```csharp
using UnitySteamKit;

SteamKitConfig.AppId = 480;
SteamKitConfig.MaxLobbyPlayers = 4;
SteamKitConfig.LocalDevPort = 7777;
SteamKitConfig.LobbyGameValue = "MyTestGame"; // 房间列表过滤值，测试项目建议改成独有的值
SteamKitConfig.LobbyVersionValue = "1";
SteamKitConfig.RoomNameSuffix = "的房间";
```

未设置的字段使用默认值（AppId=480、过滤键 game/version、状态 waiting/playing 等）。

## 5. 最小接入示例

```csharp
using Unity.Netcode;
using UnitySteamKit;
using UnityEngine;

public class SteamKitSmokeTest : MonoBehaviour
{
    SteamManager m_Steam;
    LobbyManager m_Lobby;
    NetworkManager m_Net;

    void Start()
    {
        SteamKitConfig.LobbyGameValue = "MyTestGame";

        m_Steam = gameObject.AddComponent<SteamManager>();
        m_Lobby = gameObject.AddComponent<LobbyManager>();
        m_Lobby.Initialize();

        m_Lobby.OnRoomListUpdated += rooms => Debug.Log($"[Test] 房间数={rooms.Count}");
        m_Lobby.OnLobbyEntered += (id, isHost) => Debug.Log($"[Test] 进入房间 {id}, isHost={isHost}");
        m_Lobby.OnLobbyError += msg => Debug.LogWarning("[Test] Lobby 错误：" + msg);

        if (m_Steam.InitSteam())
        {
            Debug.Log($"[Test] Steam OK: {PlayerIdentity.PlayerName} / {PlayerIdentity.LocalSteamId}");
            m_Lobby.RefreshRoomList();
        }
        else
        {
            Debug.LogWarning("[Test] Steam 初始化失败（本地联调仍可用）");
        }

        // NGO NetworkManager 不能重复挂，已有则直接取用
        m_Net = GetComponent<NetworkManager>();
        if (m_Net == null) m_Net = gameObject.AddComponent<NetworkManager>();
        if (m_Net.NetworkConfig == null) m_Net.NetworkConfig = new NetworkConfig();
    }

    // 可绑定到按钮
    public void CreateRoom() => m_Lobby.CreateRoom();
    public void LocalHost()
    {
        LocalDevMode.Enable(m_Net, 7777);
        m_Net.StartHost();
    }
    public void LocalJoin()
    {
        LocalDevMode.Enable(m_Net, 7777);
        m_Net.StartClient();
    }
}
```

说明：
- 真实 Steam 模式：本包只负责 Steam 会话与 Lobby；实际 NGO 连接由业务层把 `NetworkConfig.NetworkTransport` 设为 `SteamNetworkingSocketsTransport`，并用 `LobbyManager.GetHostSteamId(lobbyId)` 得到房主 SteamId 再 `StartClient/StartHost`。
- 本地联调模式：调用 `LocalDevMode.Enable(networkManager, port)` 即可（同时写入 Mock 身份并切换传输）；连接前也可再次 `LocalDevMode.EnsureTransport(networkManager)` 刷新配置。

## 6. 验证清单（必须逐项给证据）

### 6.1 编译
- 目标项目 Console 无 error；特别确认包脚本参与编译（出现 `UnitySteamKit.Runtime.dll`）。

### 6.2 本地双实例（不验证 Steam Lobby/SDR，只验证包能驱动 NGO 本机回环）
1. 同一工程复制一份或使用 ParrelSync，打开两个 Editor 实例。
2. 实例 A 调用 `LocalDevMode.Enable(net, 7777); net.StartHost();`
3. 实例 B 调用 `LocalDevMode.Enable(net, 7777); net.StartClient();`
4. 预期：
   - 两个实例的 `PlayerIdentity.PlayerName` 都是 `Dev-xxxx` 且 `LocalSteamId` 非 0、互不相同；
   - 两边 `NetworkManager` 均进入连接状态（`IsHost`/`IsClient` 为 true，客户端 `OnClientConnectedCallback` 触发）；
   - 日志出现 `[DevLocal] 本地联调模式已启用`。

### 6.3 真实 Steam（若目标项目有第二个 Steam 账号）
1. 本机 Steam 已登录，根目录有 `steam_appid.txt=480`。
2. 启动后 `SteamManager.InitSteam()` 返回 true，日志 `[Steam] 初始化成功`，`PlayerIdentity` 是真实账号。
3. `LobbyManager.RefreshRoomList()` 触发 `OnRoomListUpdated`（即使 0 个房间也算回调成功）；`CreateRoom()` 触发 `OnLobbyEntered(..., isHost:true)`。
4. 另一账号用同一 `LobbyGameValue`/`LobbyVersionValue` 能刷到房间、加入并 `OnLobbyEntered(..., isHost:false)`。

## 7. 已知坑与边界

- **不要**在本地联调模式中调用 `SteamMatchmaking`/Lobby 流程；该模式绕过 Steam Lobby，不模拟它。
- 本地联调只使用 `UnityTransport`（`127.0.0.1:7777`），不要用它验证 Steam Lobby 与 SDR P2P。
- 480 测试 AppID 打成 exe 双击闪退的常见原因：exe 旁缺 `steam_appid.txt`（本包 Editor 后处理会在构建后复制）。
- `LocalDevMode.Enable` 每次进程生成随机 Mock ID，不同实例天然不同；不要把该 ID 当真实 SteamId 存档或上报。
- 包内没有业务玩法/UI/计分，目标项目需要自己写玩法同步与 UI。
- 检查停用：`SteamManager.ShutdownSteam()` 只回收自己写入的真实身份，不影响 Mock 身份。

## 8. 给目标项目 AI 的一段提示词（可直接粘贴）

```text
你要在纯净 Unity 项目中验证 UnitySteamKit 工具包。
1) 先阅读项目内 Assets/UnitySteamKit/AI_INTEGRATION.md（或包目录 SteamKit/AI_INTEGRATION.md）和 README.md。
2) 确认依赖：Steamworks.NET（com.rlabrecque.steamworks.net）、Netcode for GameObjects 1.x、steam_appid.txt(480)。缺少的文件从 NoFamilyGame 工程的 Packages 目录复制，不要改包内源码。
3) 按文档第 5 节写一个最小启动脚本（不写玩法、不写 UI 业务），配置 SteamKitConfig 后完成第 6 节验证清单：先证明编译通过，再证明本地双实例 Host/Client 连通（Mock 身份不同、NGO 连接成功），若条件允许再做真实 Steam Lobby 验证。
4) 输出：每项检查 PASS/FAIL + 日志证据 + 改动文件清单；遇到包缺陷只记录并反馈，不擅自修改 Assets/UnitySteamKit 下代码。
```
