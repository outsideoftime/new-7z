# 7-Zip 引擎源码补丁

这里的文件对应上游 `7zSdk/7z2605-src.7z` 解压后的同路径文件。`scripts/build-native.ps1`
每次构建前把本目录内容覆盖到 `7zSdk/Source`，内容有变化时触碰时间戳让 nmake 重编。

当前补丁（基于 7-Zip 26.05 官方源码）：

- `CPP/7zip/Compress/ZstdRegister.cpp`（新增）：把引擎内置的 Zstandard 解码器
  注册为 7z 容器方法 `0x4F71101`（7-Zip Zstandard Edition 使用的方法 ID），
  使 New7z 能解压 zstd 压缩的 7z。只注册解码器，不提供创建。
- `CPP/7zip/Bundles/Format7zF/Arc.mak`：在上游文件基础上把 `ZstdRegister.obj`
  加入压缩对象列表。

升级 7-Zip 源码版本时，需要重新以新版本 `Arc.mak` 为基础生成补丁，并确认
`ZstdDecoder.h` 的类名、`RegisterCodec.h` 的宏与上游一致。
