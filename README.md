# demo（无锁版）工程交付说明

本包是 **`demo_unlocked_v2.5_vc10_20261128.apk`** 对应的工程源文件，用于重新打包或继续开发。

## 目录内容

```
Assets/           工程资源（脚本、场景、模型、材质）
ProjectSettings/  Unity 工程设置（包名、版本号、XR 配置等）
Packages/         manifest.json / packages-lock.json
PICO_SDK/         PICO 官方 SDK（本地包，见下方"必须改的路径"）
```

## 环境要求

- **Unity 版本：6000.5.8f1**（其他版本可能提示工程版本不兼容；升级需谨慎，会影响 XR/渲染包版本）
- Android 打包模块（Unity Hub 里勾选 Android Build Support + OpenJDK + SDK/NDK）

## 必须改的路径（重要）

`Packages/manifest.json` 里 PICO SDK 是以**本机绝对路径**引用的：

```json
"com.unity.xr.picoxr": "file:D:/PICO_SDK",
```

两种处理方式，任选其一：

1. 把本包里的 `PICO_SDK` 放到 `D:\PICO_SDK`（保持这个路径）；或
2. 改成你机器上的实际路径，例如 `"file:D:/work/PICO_SDK"`。

改完保存，Unity 重新打开工程时会自动加载该包。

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
