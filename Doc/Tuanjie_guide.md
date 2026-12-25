# 使用团结引擎编译

## 团结引擎版本

- Tuanjie Editor 1.11.4（`2022.3.62t21`，对齐 Unity 2022.3.62），需要安装 OpenHarmony 模块并激活许可证
- DevEco Studio 26.0.0 或 26.0.1（最低兼容 API 13）

仓库中的工程使用 Unity 6000.3.17f1 保存。**不要用团结引擎直接打开仓库**，应先用脚本生成一份转换后的工程副本。

## OpenHarmony

```bash
git submodule update --init --recursive

# 生成或更新工程副本；路径只能包含字母、数字、"."、"_"、"-"
python3 Tools/Tuanjie/prepare_project.py "$HOME/MajdataPlay-Tuanjie"
```

Windows 上使用 `py -3 Tools\Tuanjie\prepare_project.py C:\MajTuanjie`，副本路径应尽量短，避免超过 260 个字符的限制。
OpenHarmony 用的 SQLite 原生库已提交到仓库，只有升级 SQLite 时才需要运行 `Tools/Tuanjie/build_sqlite.sh`。

之后用团结引擎打开副本，或从命令行构建。参数、签名方式和转换内容见 [Tools/Tuanjie/README.md](../Tools/Tuanjie/README.md)。

脚本会在副本中为 SkiaSharp 和 FFmpeg 的程序集定义添加 `OpenHarmony` 平台，并为该平台启用 FFmpeg 原生库，不需要手动修改。
FFmpeg 原生库是子模块中的 Git LFS 对象，缺失或仍是指针文件时脚本会报错停止。
不要把这项修改提交到仓库：Unity 6 不认识该平台名，会报错。

## 其他

- 副本由脚本维护，不要把其中的 `ProjectSettings`、`Packages` 或资源提交到仓库
- 副本包含仓库的全部资源，不要上传或分享
