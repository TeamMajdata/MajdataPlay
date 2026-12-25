# 使用团结引擎编译

## 团结引擎版本

- Tuanjie Editor 1.11.4（`2022.3.62t21`，对齐 Unity 2022.3.62），需要安装 OpenHarmony 模块并激活许可证
- DevEco Studio 26.0.0（SDK 26.0.0；最低兼容 API 13）

仓库中的工程使用 Unity 6000.3.17f1 保存。**不要用团结引擎直接打开仓库**，应先用脚本生成一份转换后的工程副本。

## OpenHarmony

```bash
git submodule update --init --recursive

# 安装 DevEco Studio 后执行一次，编译 OpenHarmony 用的 SQLite 原生库
bash Tools/Tuanjie/build_sqlite.sh

# 生成或更新工程副本；路径只能包含字母、数字、"."、"_"、"-"
bash Tools/Tuanjie/prepare_project.sh "$HOME/MajdataPlay-Tuanjie"
```

之后用团结引擎打开副本，或从命令行构建。参数、签名方式和转换内容见 [Tools/Tuanjie/README.md](../Tools/Tuanjie/README.md)。

脚本会在副本中为 `SkiaSharp.asmdef` 和 `SkiaSharp.Unity.asmdef` 添加 `OpenHarmony` 平台，不再需要手动修改。
不要把这项修改提交到仓库：Unity 6 不认识该平台名，会报错。

## 其他

- 副本由脚本维护，不要把其中的 `ProjectSettings`、`Packages` 或资源提交到仓库
- 副本包含仓库的全部资源，不要上传或分享
