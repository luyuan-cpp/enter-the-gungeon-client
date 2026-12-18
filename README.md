# Unity 全主流平台客户端 (灵铳镇地宫)

- **3 大运行时底座 + 1 层 `IPlatformService` 平台适配接口**（登录、票据、好友邀请、支付、广告、云存档与上报统一收口，玩法与同步零平台耦合）：
  1. **PC / 桌面端（Win/macOS）**：Steam / Steam Deck / WeGame / Epic / TapTap PC / itch.io，键鼠 + 手柄双输入，16:9 / 16:10 安全区。
  2. **原生移动端（Android / iOS / HarmonyOS NEXT）**：TapTap / 好游快爆 / B 站 / 4399 / App Store / Google Play / 主流安卓商店 / 鸿蒙，触控虚拟摇杆、刘海与折叠屏安全区、ASTC 分包热更。
  3. **WebGL / WASM 小游戏与网页**：微信 `wx.*` / 抖音 `tt.*` / 快手 / QQ / B 站 / 支付宝 / 快游戏 / Discord Activities / YouTube Playables / Poki / CrazyGames / Telegram Mini Apps；仅用 **WSS / HTTPS**，Addressables / CDN 远端加载，首包严格 `<= 4 MiB`。
  4. **主机预留**：Switch(2) / PS5 / Xbox Series X|S 统一手柄映射与 UGUI 焦点导航，确保场景挂载 `EventSystem`。
- **序列化约定**：所有服务端响应均使用扁平数组字段兼容 Unity `JsonUtility`。