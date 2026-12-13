# demo（无锁版）工程交付说明

本包是 **`demo_unlocked_v2.5_vc10_20261128.apk`** 对应的工程源文件，用于重新打包或继续开发。

## 目录内容

```
Assets/           工程资源（脚本、场景、模型、材质）
Assets/Config/    关卡配置表 levels.csv（唯一编辑源，见下方"关卡配置表"）
ProjectSettings/  Unity 工程设置（包名、版本号、XR 配置等）
Packages/         manifest.json / packages-lock.json
PICO_SDK/         PICO 官方 SDK（本地包，见下方"PICO SDK 路径"）
```

## 环境要求

- **Unity 版本：6000.5.8f1**（其他版本可能提示工程版本不兼容；升级需谨慎，会影响 XR/渲染包版本）
- **Git LFS**（模型和部分 SDK 文件用 LFS 存储，见下一节）
- Android 打包模块（Unity Hub 里勾选 Android Build Support + OpenJDK + SDK/NDK）

## 从 Git 克隆（必读）

仓库里的 `*.fbx`（51 个）以及 PICO SDK 的部分文件是 **Git LFS 指针**，不是真实二进制。
不装 LFS 直接克隆，Unity 会导入失败、场景模型全部丢失。

```bash
git lfs install                       # 每台机器只需一次
git clone <仓库地址> MRPoroject
cd MRPoroject
git lfs pull                          # 还原约 664 MB 的 LFS 对象
git lfs fsck                          # 应输出 "Git LFS fsck OK"
```

验证已还原（应显示真实 FBX 二进制头，而不是 `version https://git-lfs.github.com/spec/v1`）：

```bash
head -c 20 Assets/Models/Aircraft/aircraft.fbx
```

> 若克隆时忘记 LFS，随时补 `git lfs pull` 后重启 Unity 即可。
> 首次打开还需联网下载 registry 包（URP 17.5.0、XRI Toolkit 3.5.1 等）并重建
> `Library/`（约 2.4 GB 缓存），导入耗时较长属正常，不要中断。

## PICO SDK 路径（保持目录结构即可）

`Packages/manifest.json` 中 PICO SDK 是**相对路径本地包**：

```json
"com.unity.xr.picoxr": "file:../PICO_SDK",
```

即 `PICO_SDK/` 必须与 `Packages/` 同级，都在工程根目录下。**克隆后不要移动或改名这个目录**，
也不需要改 manifest；Unity 打开工程时会自动加载该包。

> `Library/`、`Logs/`、`*.csproj` 等 Unity 生成物已被 `.gitignore` 排除，会自动重建，属正常。

## 关卡配置表

**唯一编辑源：`Assets/Config/levels.csv`**。改关卡、步骤文案都改这一份，编辑器工具
（`Tools → Aircraft → Level Config / Open Config CSV`、`Validate Config`）也指向这里。

运行时用 `Resources.Load<TextAsset>("Config/levels")` 读取，而 Unity 规定该 API 只能读
`Resources/` 目录下的资源（打包后同样如此）。因此 `Assets/Editor/ConfigSync.cs` 会在
源表变化或编辑器启动时，把它**按字节镜像**到 `Assets/Resources/Config/levels.csv`：

- `Assets/Config/levels.csv` → 人编辑的源表，提交到 Git
- `Assets/Resources/Config/levels.csv` → 自动生成的运行时副本，**不要手动改**（改了会被覆盖）

需要立即同步可用菜单 `Tools → Aircraft → Level Config / Sync Config To Resources`。
两份内容不一致时以 `Assets/Config/` 为准。

## 打开与打包

1. Unity Hub → Add → 选择本工程目录 → 用 6000.5.8f1 打开（首次导入较慢，会重建 `Library`）。
2. 出包：菜单 `Tools → Aircraft → Demo Build demo APK`。
   - 产物：`Builds/demo.apk`
   - 包名：`com.defaultcompany.enginedemo.aircraftparts.demo`
   - 版本：2.5 / versionCode 10
3. 也可用命令行（不开界面）：

```
Unity.exe -batchmode -nographics -quit -projectPath "<工程路径>" -buildTarget Android ^
  -executeMethod EngineCourse21Setup.BuildDemo -logFile "<工程路径>/Builds/build.txt"
```

## 说明

- 本版本**不含设备授权锁**（`LicenseGuard` 已从工程中删除），任何 PICO 设备都能运行。
- 其他可用打包入口（同一份工程）：
  - `Tools → Aircraft → V45 Build test4.5 APK` → 4.4 的包名 + 总览看模型，无锁（`Builds/test4.5.apk`）
- 场景由编辑脚本生成：`EngineCourse21Setup.SetupFromCommandLine()` 会从
  `Assets/Scenes/AircraftPartsTest13.unity` 重新生成 `Assets/Scenes/AircraftPartsTest26.unity`。
  因此**不要在 Unity 里手工拖动部件后保存**——下次打包会被覆盖；需要调位置请改脚本常量或组件序列化值。
- 替换发动机模型：用同名 FBX 覆盖 `Assets/Models/EngineV21/engine_v21.fbx`，
  **不要删除 `.meta`**；部件对象名必须保持（`Screw_A_Outer`、`Clamp_A_Upper`、`Mesh_0.001` 等 11 个）。
