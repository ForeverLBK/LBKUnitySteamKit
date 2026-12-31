# Demo2D — 2D 横板房间 / 移动同步示例

最小可运行示例：一个平台、一个 `Rigidbody2D` 本地玩家（A/D 左右移动），带 Steam 房间搜索 / 创建 / 加入，以及本地双 Editor 联调；其他玩家进入后自动创建彩色方块代理并同步位置。

## 前置依赖

1. 包：`LBKUnitySteamKit`（本包）
2. `com.rlabrecque.steamworks.net`（Steamworks.NET，复制到 `Packages/`，示例编译必需。Git URL 必须带 `?path=`：`https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net`）
3. `com.community.netcode.transport.steamnetworkingsockets`（社区 Steam Transport，复制到 `Packages/`，示例编译必需；报 `Netcode.Transports` 找不到就是缺了它。Git URL 必须带 `?path=`：`https://github.com/Unity-Technologies/multiplayer-community-contributions.git?path=/Transports/com.community.netcode.transport.steamnetworkingsockets`，只填仓库根地址会报 `No package manifest was found`）
4. `com.unity.netcode.gameobjects` 1.14.1（本包 `package.json` 自动安装，带入 `com.unity.transport`）
5. 项目根目录 `steam_appid.txt`，内容 `480`

> 示例的 `LBKUnitySteamKit.Demo2D.asmdef` 直接引用上述程序集（硬依赖）。

## 导入

Unity Package Manager 选中 `LBKUnitySteamKit` → **Samples** → 导入 **2D Demo (Rooms + A/D Movement)**。

打开导入后的场景：`Assets/Samples/LBKUnitySteamKit/<version>/2D Demo/Demo2D.unity`。

## 快速验证

### 本地联调（一台电脑，双 Editor，不需要第二个 Steam 账号）

1. 用两份编辑器实例打开同一个工程（复制工程或 ParrelSync）。
2. 实例 A 点击 **Create Local Host**。
3. 实例 B 点击 **Join Local Client**（连接 `127.0.0.1:7777`）。
4. 两侧按 **A / D** 移动；对方窗口会出现彩色方块并同步移动。

### Steam 房间（真实联机）

1. 两个不同 Steam 账号分别运行（两台机器或一份 Editor + 一份构建包），均登录 Steam 客户端。
2. 实例 A 点击 **Create Room**。
3. 实例 B 点击 **Search Rooms**，在列表中点 **Join**。
4. 进入后按 **A / D** 移动，互相看到对方方块。

## 代码说明

- `Demo2DBootstrap.cs`：场景与 IMGUI 面板，负责房间按钮、玩家/平台/相机运行时生成、远端玩家代理维护。
- `Demo2DNetwork.cs`：NGO 连接与位置快照同步（Host 权威收集并广播 50ms 快照；本地模式走 `LocalDevMode`，Steam 模式走 `SteamNetworkingSocketsTransport`）。
- `Demo2DPlayer.cs`：本地玩家 `Rigidbody2D` 的 A/D 横向移动。

## 同步频率与延迟配置

`Demo2D.unity` 中的 `Demo2DBootstrap` 组件在 Inspector 暴露两个参数：

| 参数 | 默认 | 作用 |
|---|---|---|
| `syncRateHz` | 50 | 位置同步频率（5~60Hz）。越高越跟手、流量越大；真实联网常用 20~30Hz，本地双 Editor 可用 50~60Hz |
| `remoteInterpSpeed` | 30 | 远端代理插值收敛速度（5~60）。越小越平滑但延迟更大；越大越跟手但可能抖动，推荐 15~40 |

延迟来源与常见解决思路（按投入从低到高）：

1. **提高同步频率**（本示例可配）：降低状态到达间隔，但会增加带宽与 CPU。
2. **调快插值收敛**（本示例可配）：牺牲少量平滑度换跟手。
3. **外推 / Dead Reckoning**：按速度预测远端下一步位置，误差大时校正，可进一步降观感延迟。
4. **输入同步**：只同步 A/D 按键和角色状态，双方本地模拟移动；横板匀速移动场景可做到接近零延迟（需要处理纠偏）。
5. **客户端预测 + 服务器回滚**：适合动作/射击类，本示例未实现。

## 注意

- `steam_appid.txt` 内容为 480（Spacewar 测试 AppID）时，如果本机未安装 Spacewar，请依赖项目根目录 `steam_appid.txt` 直接 `SteamAPI.Init()`（包内 `SteamManager` 对 480 已做保护）。
- 本地联调模式绕过 Steam Lobby（不验证 Lobby 与 SDR P2P），Steam 房间需要真实 Steam 账号验证。
- 本示例的房间过滤值使用 `LBKUnitySteamKitDemo2D`，避免和其他 480 测试项目串房。
