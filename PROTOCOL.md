# Shine60 HEのUSBプロファイル切り替え

sharkfinで編集した設定はキーボード本体のプロファイルに保存されます。このアプリは選択中のプロファイルをUSBで調べ、Windowsの前面アプリに応じて切り替えます。

| 対応する機器ID | USB VID:PID | コントローラー |
| --- | --- | --- |
| 2836 | `3151:5029` | `ry5088_shine60_dm_8k` |
| 2832 | `3151:5030` | `ry5088_shine60_8k_1k` |

WindowsではHIDの設定用コレクション（Usage Page `0xFFFF`、Usage `2`）を開きます。レポートIDの `0` と64バイトのデータを合わせて65バイトです。データの先頭7バイトの合計を下位8ビットに丸め、`0xFF` から引いた値をデータの8バイト目に置きます。

| 操作 | gen2のコマンド | 引数または応答 |
| --- | --- | --- |
| 機器IDの取得 | `0x8F` | 32ビットの機器ID |
| 選択中プロファイルの取得 | `0x84` | 0始まりの番号 |
| プロファイルの選択 | `0x04` | 0始まりの番号 |

選択前に機器IDと現在の番号を照合し、選択後に同じ番号を読み戻します。すでに対象の番号が選ばれている場合は読み取りで完了します。

[sharkfinのShine60対応表](https://getsharkfin.com/boards/veekos-shine60) · [公開プロトコル仕様](https://github.com/dniminenn/sharkfin/blob/master/docs/PROTOCOL.md) · [Windows HIDドキュメント](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_setfeature)
