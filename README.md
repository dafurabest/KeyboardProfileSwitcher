# Keyboard Profile Switcher

Keyboard Profile Switcher is a Windows utility that selects a keyboard's onboard profile when the foreground application changes. Add one rule per executable and choose a default profile for unlisted applications.

The keyboard stores the keymap and switch settings for each profile. Configure those profiles with sharkfin, then use the switcher to select them over USB.

| Example executable | Profile |
| --- | --- |
| `DJMAX RESPECT V.exe` | 2 |
| `Editor.exe` | 3 |
| Unlisted applications | 4 |

![Windows interface with two executable rules and a default profile](docs/preview.png)

## Supported hardware

| Keyboard | Connection | USB ID | Device ID | Verified in this preview |
| --- | --- | --- | --- | --- |
| Veekos Shine60 HE | USB cable | `3151:5029` | `2836` | Simulated Windows HID and foreground switching |
| Veekos Shine60 HE | USB cable | `3151:5030` | `2832` | Device identity and protocol tests |

This is a **0.4.0 preview**. Physical-device testing of this build on Windows is pending. Requires Windows 10 or 11 with .NET Framework 4.7.2 or later.

## 使い方

1. sharkfinでキーボード本体のプロファイルを設定し、設定画面を閉じます。Shine60はUSBケーブルで接続します。
2. ZIPを展開し、`KeyboardProfileSwitcher.exe` を起動します。
3. **アプリ別ルール** に実行ファイル名を入力し、各行の **Profile** を選びます。**起動中のアプリから追加** で実行ファイル名を選べます。
4. **未登録のアプリで使う Profile** を選び、**自動連動を開始** を押します。設定だけを編集するときは **ルールを保存** を押せます。
5. **通知領域へ最小化** で連動を続けながら画面をしまえます。停止すると、未登録のアプリ用に選んだプロファイルに戻ります。

初回は `DJMAX RESPECT V.exe` がProfile 2、未登録のアプリがProfile 1です。旧Shine60 Switcherの対象アプリ設定がある場合は、初回にその名前を読み込みます。

手動で確かめるときは、連動を停止して **手動で切り替え** を使います。動作ログとルールは `%LOCALAPPDATA%\KeyboardProfileSwitcher` に保存されます。

## Development

`build.cmd` builds the application with the .NET Framework C# compiler on Windows. `tests\run-tests.cmd` exercises rule matching, settings, device identification, profile reports and recovery from communication errors.

The foreground policy and USB device client are separate. A new keyboard needs device identification, an active profile read and a profile selection operation. The supported Shine60 device IDs and protocol references are documented in [PROTOCOL.md](PROTOCOL.md).
