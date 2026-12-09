# 测试字体使用说明

`latin` 目录中的字体由项目作者创作并保留版权，仅授权随本项目源代码分发和用于本项目测试。字体将另行发布；其他用途需获得作者许可。

`gpos` 目录中的 Noto Sans Devanagari 样本按 SIL Open Font License 1.1 分发；其来源和静态化处理记录在该目录的 `OFL.txt` 与 `NOTICE.txt` 中。

测试字体不是 Apache-2.0 代码许可证的一部分，也不包含在任何 NuGet 包里。

覆盖率流水线使用其中的 `base.ttf`、`base.otf` 和 `fixture-cff.otf`，仅用于仓库源码测试。文件及 SHA-256 锁定在 `../coverage-corpus.json`；Python/fontTools 运行方式见 `../../coverage-requirements.txt` 和 `../../coverage.py`。
