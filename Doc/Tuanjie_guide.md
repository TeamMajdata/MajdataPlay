# 使用团结引擎编译

## 团结引擎版本

Tuanjie Editor 1.8.5 对齐于 2022.3.62f3

## OpenHarmony

需要在以下文件的 `includePlatforms` 中添加 `OpenHarmony`：

- `ThirdParty\SkiaForUnity\SkiaSharp-Bindings\SkiaSharp.asmdef`
- `ThirdParty\SkiaForUnity\Runtime\SkiaSharp.Unity.asmdef`

## 其他

git提交时避免提交 `Assets/fonts` , `ProjectSetttings`, `Packages` 内文件
