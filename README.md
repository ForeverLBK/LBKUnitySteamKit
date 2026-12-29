# LBKUnitySteamKit

Steam 联机基础工具包（不含业务玩法代码）的 UPM 单仓库，内置全部第三方依赖，支持「导入即用」。

## 仓库结构

```text
Packages/
  com.unitysteamkit.core/                                核心包：Steam 会话 / Lobby / 身份 / 本地双 Editor 联调 / 2D 示例
  com.rlabrecque.steamworks.net/                         Steamworks.NET（MIT，2025.165.0，含原生 steam_api64.dll）
  com.community.netcode.transport.steamnetworkingsockets/ Steam P2P Transport for NGO（社区包，1.0.1）
```

## 安装（自包含，三条 Git URL）

在目标项目 `Packages/manifest.json` 的 `dependencies` 添加：

```json
"com.unitysteamkit.core": "https://github.com/ForeverLBK/LBKUnitySteamKit.git?path=/Packages/com.unitysteamkit.core#v1.2.0",
"com.rlabrecque.steamworks.net": "https://github.com/ForeverLBK/LBKUnitySteamKit.git?path=/Packages/com.rlabrecque.steamworks.net#v1.2.0",
"com.community.netcode.transport.steamnetworkingsockets": "https://github.com/ForeverLBK/LBKUnitySteamKit.git?path=/Packages/com.community.netcode.transport.steamnetworkingsockets#v1.2.0"
```

- `com.unity.netcode.gameobjects` 1.14.1 与 `com.unity.transport` 由核心包 `package.json` 自动安装
- 项目根目录放置 `steam_appid.txt`，内容 `480`（开发期；正式发布换自有 AppID 并移除该文件）
- 本地联调不需要第二个 Steam 账号；真实 Steam 房间需登录 Steam 客户端

## 示例

Package Manager 选中 `LBKUnitySteamKit` → **Samples** → 导入 **2D Demo (Rooms + A/D Movement)**，打开 `Demo2D.unity`：

- 搜索房间 / 创建房间 / 加入房间（Steam Lobby）
- 本地双 Editor 联调（Create Local Host / Join Local Client，`127.0.0.1:7777`）
- 一个平台 + `Rigidbody2D` 玩家，A/D 左右移动；其他玩家进入后自动创建方块代理并同步位置

详见 [核心包 README](Packages/com.unitysteamkit.core/README.md)、[AI 接入说明](Packages/com.unitysteamkit.core/AI_INTEGRATION.md)、[示例 README](Packages/com.unitysteamkit.core/Samples~/Demo2D/README.md)。

## 包的关系

- `Steamworks.NET`：Valve Steamworks SDK（C++）的第三方 C# 封装，负责 SteamAPI 初始化、回调、Lobby、SteamNetworkingSockets 等底层接口。
- `SteamNetworkingSockets Transport`：NGO 的 `NetworkTransport` 实现，把 NGO 的消息通过 SteamNetworkingSockets P2P 收发，无需端口映射；依赖 Steamworks.NET 与 NGO。
- `LBKUnitySteamKit`：在两者之上提供 Steam 会话、Lobby、统一身份 `PlayerIdentity` 与本地联调 `LocalDevMode`，不包含玩法业务代码。
