## PCNemu-kun v1.1.1

「残り利用時間」の見出しを維持し、数値を**次の使用禁止時間までの残り時間**に変更しました。

- 例えば、禁止開始が22時で現在20時30分なら「1時間30分」と表示します。
- 使用禁止時間中は「0時間00分」、有効な禁止時間の設定がない場合は「制限なし」です。
- 日付・週をまたぐ予定にも対応し、1分未満の端数は切り上げます。
- 保存済みのスケジュールを基準に表示し、テストモードや「今日だけ停止」でも予定までの時間を確認できます。

小さい画面、鮮明な文字、無地の青いZは引き続き採用しています。

**ダウンロードするファイル: `PCNemu-kun_Setup_win-x64.exe`**

起動中の旧版を通知領域から終了してからインストールしてください。設定と利用時間は引き継がれます。必要な.NETランタイム・画像・効果音は同梱されています。

English: The “Time remaining” heading is unchanged. Its value now counts down to the next scheduled blocked period, in hours and minutes, rather than a daily usage quota. It shows zero during blocked hours and “No limit” when no blocked periods are enabled. Partial minutes round up. The countdown follows the saved schedule, including in test mode or while paused today. Quit the old version before installing. Settings and usage data are retained.

简体中文：“剩余使用时间”标题保持不变，数值改为距离下一个禁用时段的小时数和分钟数。禁用时段内显示零，没有启用的禁用时段则显示“无限制”。不足一分钟时向上取整。倒计时依据已保存的日程，在测试模式或暂停今天时也可查看。安装前请退出旧版；更新会保留设置和使用记录。
