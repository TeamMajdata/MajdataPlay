# 输入 → 判定：JudgeDiff 基线实测（当前方案）

| 项 | 内容 |
| --- | --- |
| 目的 | 在"固定合成输入"下量出当前帧量化方案的 JudgeDiff 行为，作为时钟改造的对照基线 |
| 结论 | 判定差值不是"按键相对音符的误差"，而是"音符到下一帧边界的距离"；抖动等于一帧的均匀分布 |
| 状态 | 已实测，三个用例全部通过 |
| 关联 | 时钟改造方案《输入 → 判定：时钟改造方案》，本轮已不在仓库 `Doc/` 中 |
| 代码 | [JudgeDiffQuantizationTests.cs](../Assets/Tests/PlayMode/Game/Notes/JudgeDiffQuantizationTests.cs) |

## 1. 摘要

对"按准时"（±0 误差）的合成按键，当前方案测到的 JudgeDiff 在 60Hz 下为 **0 ~ 15.97ms，均值 7.99ms，标准差 4.81ms**，并且**全部判为 Perfect**。也就是说：档位看起来没问题，但报告给玩家的"差了多少毫秒"整体偏晚半帧，且抖动是全帧量级。

三个可直接引用的结论：

1. **判定值 = 音符到下一帧边界的距离**，不是按键误差。误差恒为正（迟），上界恰好一帧。
2. **同一帧内的按键完全不可分辨**：0ms、2ms、5ms 三个不同时刻的按键，测得的 JudgeDiff 都是 11.667ms。
3. **同一个物理误差，档位随谱面相位变化**：固定"迟 10ms"（本应在 Perfect 内），实测落点 10.4 ~ 26.4ms，档位在 Perfect 与 LatePerfect2nd 之间翻转。

## 2. 测量方法

### 2.1 合成输入怎么进入判定

生产链路是"设备跳变 → `InputManager` 每帧取一次快照 → `NoteManager` 复制 → 音符轮询"。测试复现这个语义：

- **按键投递**：把一次按键投递到"按下时刻之后的第一个帧"。这正是 `InputManager.OnPreUpdate` 一帧一次设备快照所做的事，见 [GameUpdater.cs](../Assets/Scripts/Global/GameUpdater.cs:75)。
- **输入注入**：[GameplayRig.SetButton](../Assets/Tests/PlayMode/Game/Notes/Support/GameplayRig.cs:362) 直接写 `InputManager` 的帧状态数组，等价于设备快照的产物。
- **之后全走生产代码**：[GameplayRig.Step](../Assets/Tests/PlayMode/Game/Notes/Support/GameplayRig.cs:346) 按 `NoteManager.OnPreUpdate → OnUpdate → OnLateUpdate` 的真实顺序驱动，`TapDrop.Check` → `NoteDrop.Judge` → `End` → `ObjectCounter` 都是生产实现，记录到的 `JudgeDiff` / `JudgeResult` 就是游戏会报给玩家的值。

### 2.2 被建模的部分

帧网格（帧间隔、相位）与"按键属于哪一帧"由测试给定；音频时钟抖动、IO/驱动延迟、掉帧不在本次范围内（见 §6）。

### 2.3 用例

| 用例 | 做法 | 断言 |
| --- | --- | --- |
| `PerfectPress_ReportsDistanceToNextFrame` | 60/120/144Hz，各采样 24 个音符相位，按键误差为 0 | 实测差值 == 到下一帧边界的距离；min ≥ 0、max ≤ 一帧、均值 ≈ 半帧、σ ≈ 帧长/√12 |
| `PressesInsideOneFrame_AreIndistinguishable` | 音符相位 5ms，按键分别为 0/2/5ms | 三者差值、档位完全相同 |
| `SameInputError_ChangesGradeWithNotePhase` | 固定"迟 10ms"，扫 24 个音符相位 | 出现多于一种档位 |

## 3. 结果

### 3.1 准时按键的差值分布（每帧率 24 个相位）

| 帧率 | 帧长 | 均值 | 标准差 | 最小 | 最大 | 档位 |
| --- | --- | --- | --- | --- | --- | --- |
| 60Hz | 16.667ms | **7.986ms** | **4.807ms** | 0.000ms | 15.972ms | Perfect ×24 |
| 120Hz | 8.333ms | 3.993ms | 2.404ms | 0.000ms | 7.986ms | Perfect ×24 |
| 144Hz | 6.944ms | 3.328ms | 2.003ms | 0.000ms | 6.655ms | Perfect ×24 |

与理论值对照（相位在 `[0, P)` 上连续均匀时，均值为 `P/2`、σ 为 `P/√12`）：24 点离散采样的均值为 `23P/48`，与实测完全一致；σ 分别为 4.807 / 2.404 / 2.003，对应理论值 4.811 / 2.406 / 2.005。

60Hz 下的阶梯（相位 `ψ`，帧长 `P`，差值 = `P − ψ`）：

| 相位 | 0 | P/24 | 2P/24 | 4P/24 | 8P/24 | 12P/24 | 18P/24 | 23P/24 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 实测差值 | 0.000 | 15.972 | 15.278 | 13.889 | 11.111 | 8.333 | 4.167 | 0.694 |
| 档位 | Perfect | Perfect | Perfect | Perfect | Perfect | Perfect | Perfect | Perfect |

注意：60Hz 下第一段 Perfect 窗口（`1 × 16.667ms`）恰好等于一帧，所以"准时按键"永远拿 Perfect——量化被窗口宽度掩盖了。但差值本身仍然偏晚，直接进入 Fast/Late 提示与判定延迟仪表。

### 3.2 同帧内不可分辨

音符相位 5ms，三个不同按键时刻：

| 按键时刻（相对音符） | 实测 JudgeDiff | 实际判定档位 |
| --- | --- | --- |
| +0ms | 11.667ms | Perfect |
| +2ms | 11.667ms | Perfect |
| +5ms | 11.667ms | Perfect |

三次完全一致。当前链路没有任何亚帧分辨率，0~5ms 的差别不可见。

### 3.3 同一输入误差的档位翻转

固定"迟 10ms"（在 Perfect 窗口内），扫 24 个音符相位，实测差值：

```text
16.7, 16.0, 15.3, 14.6, 13.9, 13.2, 12.5, 11.8, 11.1, 10.4,
26.4, 25.7, 25.0, 24.3, 23.6, 22.9, 22.2, 21.5, 20.8, 20.1, 19.4, 18.8, 18.1, 17.4
```

前 10 个相位落在 Perfect（≤16.667ms），其余 14 个落在 LatePerfect2nd（>16.667ms）。**同样的手，同样的输入，只因为音符在帧里的相位不同，档位就变了。**

## 4. 解读

设帧长 `P`、音符时刻 `T = mP + ψ`、按键相对音符的误差 `e`，按键被投递到 `F = P·ceil((T+e)/P)`，判定值为：

```text
JudgeDiff = F − T = P·ceil((ψ+e)/P) − ψ
```

因此：

- **偏差恒为正**，落在 `(e, e+P]`，即永远比真实误差更"迟"，最多多一帧；
- **分辨率被量化到 `P`**：`ψ` 的有效信息在 `ceil` 里丢掉了；
- **档位边界随 `ψ` 平移**：本来固定的 ±16.667/±33.3/±50ms 边界，实际落点会在 `[边界, 边界+P]` 之间滑动。

这解释了两个现象：玩家觉得"按准了却显示 Late"（差值偏晚半帧），以及"同一个位置时好时坏"（档位随谱面相位翻转）。

## 5. 对时钟改造的含义

这三个用例同时就是改造后的验收基线。改造完成后（判定改用映射后的按键时刻），同样的用例应变成：

| 用例 | 改前 | 改后（已实测） |
| --- | --- | --- |
| 准时按键的差值 | 0 ~ 15.97ms，σ 4.81ms | 全部为 0，σ 0 |
| 同帧三按键 | 全部 11.667ms、档位相同 | 0 / 2 / 5ms，可区分 |
| 迟 10ms × 24 相位 | 10.4 ~ 26.4ms，Perfect + LatePerfect2nd | 全部 10.0ms，全部 Perfect |

前两列由 `JudgeDiffQuantizationTests` 的前三个用例锁定；改后一列由同一文件新增的 `TimestampedPress_IsJudgedAtThePressTime` 锁定：在 60/120/144Hz、各 6 个音符相位下，-10ms / 0 / +10ms 的按键判出的差值都等于输入误差（容差 0.1ms），档位全部 Perfect。带时间戳时不再受音符相位影响。

实现上由 `Debug.InputTimestampJudge`（默认开启，隐藏设置项）控制；关闭、拿不到时间戳或映射失败时逐字回退到帧时刻，所以前三个基线用例在改造后依然通过——这同时验证了回退路径。

按下时刻的来源按设备区分：键盘/HID/串口/管道在检测到跳变的那一刻打戳；屏幕触摸用 `Touch.time`（该次触摸事件的发生时刻，与 `Time.realtimeSinceStartup` 同一时间轴，每帧与输入时钟标定一次），多指同区取最早，并单独记录每帧每个通道的点击时刻，即使区域总状态没有跳变；鼠标与指针没有事件时间，回落到采样时刻。设备侧不认识的时刻一律记 0，走回退。

窗口边缘按最小改动处理：按键检查被移到过期检查之前，因此"真实按下在窗口内、但处理帧已越过窗口"的按键不再被判 Miss；帧本身仍在窗口内时照旧放行（早侧不收紧）。窗口宽度与档位阶梯都没有改动，两个方向各有一条用例锁定这个取舍。

注意本基线只包含"帧量化"造成的抖动，真实游戏还要叠加音频时钟锁相与设备 IO 的抖动；改造只消除前者，后者由设备本身决定。

## 6. 未覆盖项

- **掉帧/长帧**：本基线用规则帧网格。若某帧耗时 2P，该帧投递的按键误差上界就变成 2P（60Hz 下 33ms）。这是量化误差按"实际帧长"放大，时钟改造同样能消除，但本次未测。
- **音频时钟抖动**：`AudioLockedGameClock` 的锁相误差与 rate 修偏，量级 ≤3ms，未进入本 harness。
- **设备/IO 延迟**：键盘 1~2ms、HID/串口 1~8ms，与判定无关，属固定项。
- **Hold / TouchHold 松手判定**：本基线只覆盖按下判定。

## 7. 复现

```powershell
./Tools/Tests/Run-UnityTests.ps1 `
  -UnityPath 'E:\Program Files\Unity\6000.3.17f1\Editor\Unity.exe' `
  -TestPlatform PlayMode `
  -TestFilter 'MajdataPlay.Tests.Game.Notes.PlayMode.JudgeDiffQuantizationTests'
```

脚本在 `%LOCALAPPDATA%\MajdataPlay.Tests` 的隔离副本中运行，不改动主工程；结果 XML 在 `Results\PlayMode.xml`，本次三个用例总耗时 < 1s（不含 Unity 启动与导入）。

实测环境：Unity 6000.3.17f1，Windows，2026-12-01。
