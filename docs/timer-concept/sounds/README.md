# 闹钟和倒计时试听音效

本目录收录 Android 开源项目（AOSP）的四个提示音，供本地设计稿试听。原始文件为 Ogg Vorbis，44.1 kHz 单声道。文件名、编码、声音和内嵌署名保持原样。

| 设计稿名称 | AOSP 原文件 | 原始标题 | 时长 |
| --- | --- | --- | --- |
| 水滴 | [Drip.ogg](https://android.googlesource.com/platform/frameworks/base/+/1cdfff555f4a21f71ccc978290e2e212e2f8b168/data/sounds/notifications/Drip.ogg) | Drip | 1.24 秒 |
| 虫鸣 | [Cricket.ogg](https://android.googlesource.com/platform/frameworks/base/+/1cdfff555f4a21f71ccc978290e2e212e2f8b168/data/sounds/notifications/Cricket.ogg) | Cricket | 0.89 秒 |
| 电子哔声 | [Alarm_Beep_01.ogg](https://android.googlesource.com/platform/frameworks/base/+/1cdfff555f4a21f71ccc978290e2e212e2f8b168/data/sounds/Alarm_Beep_01.ogg) | Piezo Alarm | 2.11 秒 |
| 蜂鸣 | [Alarm_Buzzer.ogg](https://android.googlesource.com/platform/frameworks/base/+/1cdfff555f4a21f71ccc978290e2e212e2f8b168/data/sounds/Alarm_Buzzer.ogg) | Buzzer Alarm | 1.10 秒 |

## 授权和署名

本目录的音效按 [Apache License 2.0](LICENSE.txt) 分发。[AOSP 音效构建清单](https://android.googlesource.com/platform/frameworks/base/+/1cdfff555f4a21f71ccc978290e2e212e2f8b168/data/sounds/Android.bp) 将上述四个文件列入音效包，默认许可为 `Android-Apache-2.0`。[AOSP 许可定义](https://android.googlesource.com/platform/build/soong/+/d046c2afef086a35d24222b09f4d2c4914e8a2a5/licenses/Android.bp) 指向 [许可原文](https://android.googlesource.com/platform/build/soong/+/d046c2afef086a35d24222b09f4d2c4914e8a2a5/licenses/LICENSE)。

Copyright (C) The Android Open Source Project

This product includes software developed as part of The Android Open Source Project (http://source.android.com).

Drip 和 Cricket 的文件内嵌署名为 Dave Sparks，Copyright (c) 2009 Android Open Source Project。

再分发时请附上许可全文并保留适用的版权和署名信息。修改文件后请明确标注改动。

## 文件校验

源版本为 `platform/frameworks/base` 的 `1cdfff555f4a21f71ccc978290e2e212e2f8b168`。以下为各文件的 SHA-256 校验值。

```text
5affe5f8dc5ad73bb9e8dee781dbdbbaf2e41521d4c2dfd754027a60e60de5f4  Drip.ogg
7d0899e94608d3f2e617c7f1d740d4b69bb74ce9f4132bf68912812103e38792  Cricket.ogg
536bcfb1d1e0e5a917233b268bdcdd85949a5c64941c1b96344029ac9cd008b9  Alarm_Beep_01.ogg
adf8d4a90fb218a1447a0d00cf361e0bf60d0e45530951da79462b8354103082  Alarm_Buzzer.ogg
```
