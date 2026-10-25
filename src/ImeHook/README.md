# ImeHook

Windows 低级键盘钩子 DLL。

## 编译（需要 CMake + MSVC 或 MinGW）

在 `MyIME/src/ImeHook` 目录下：

    mkdir build
    cd build
    cmake ..
    cmake --build . --config Release

产物会输出到 `MyIME/build/ImeHook.dll`。

## 注意

- 必须编译成 64 位，和 C# 应用位数一致。
- 低级键盘钩子需要宿主线程有消息循环，WPF 自带，没问题。
- 这个 DLL 只是 MVP 方案，正式版应改走 TSF。