# PCNemu-kun

**Mac版プレビュー:** [Releases一覧](https://github.com/kajid777/PCNemu-kun/releases)の「PCNemu-kun for Mac」から `PCNemu-kun_macOS_universal.dmg` を選んでください。macOS 13以降、Apple Silicon・Intel対応です。[インストール方法・権限・制限事項](macos/README.md)。以下はWindows版の案内です。

PCNemu-kun は、曜日ごとのスケジュールに合わせて Windows の利用を区切るデスクトップアプリです。黄色い額縁と黒髪のキャラクターを使った画面で、設定や今日の利用時間を確認できます。

Windows v1.1.0から、小さい画面（720×630 DIP）を公式版にしました。文字と入力欄は画面の解像度で描画し、額縁のZは無地の青を使っています。「残り利用時間」は次の使用禁止時間までを表示します。v1.1.2では、PCの時計を戻したときに利用時間の定期保存が遅れる問題を修正しました。[変更内容](RELEASE_NOTES_v1.1.2.md)・[Windows版ソースとビルド方法](windows/README.md)。

## ダウンロードとインストール

[最新版のダウンロード](https://github.com/kajid777/PCNemu-kun/releases/latest)

1. Release の **Assets** から `PCNemu-kun_Setup_win-x64.exe` をダウンロードします。
2. 旧版が起動中の場合は、通知領域の PCNemu-kun アイコンから「終了」を選びます。
3. セットアップを実行し、日本語・English・简体中文から案内の言語を選びます。
4. インストール後はスタートメニューの **PCNemu-kun** から起動します。

Windows 10 22H2 以降の x64 環境向けです。必要な .NET ランタイムは同梱されています。インストール先は現在のユーザーの `%LOCALAPPDATA%\Programs\PCNemu-kun` です。

## 操作

- **HOME** で状態と今日の利用時間を確認し、「今日だけ停止」や「アプリ終了」を操作できます。「残り利用時間」は次の使用禁止時間までを時間・分で表示します。禁止時間中は0時間00分、有効な禁止時間が設定されていない場合は「制限なし」です。
- **SCHEDULE** で曜日ごとの禁止時間帯を設定できます。時刻の入力例は `21:30-05:00` です。複数の時間帯は `;` で区切ります。
- **SETTING** で利用日の切り替わり時刻、アイドル判定、事前通知、テストモード、自動起動を設定できます。国旗を押すとアプリの表示言語を切り替えられます。

初期設定はテストモードです。スケジュールを確認してからテストモードを解除すると、禁止時間帯に入って60秒の保存猶予を取った後に Windows をロックします。

「－」は最小化、「×」は画面を閉じて監視を継続します。アプリを終了するには HOME または通知領域の「終了」を使ってください。

## 更新とアンインストール

新しいバージョンのセットアップを実行すると、設定と利用記録を引き継いで更新できます。設定と利用記録は `%LOCALAPPDATA%\PCNemuNemu` に保存します。

アンインストールは Windows の「インストールされているアプリ」から行えます。設定と利用記録はアンインストール後も残ります。

現在のセットアップは未署名です。Windows に発行元を確認できない旨が表示される場合があります。

## English

PCNemu-kun is a Windows desktop app for setting blocked hours by day of the week. It displays today's active usage time and supports Japanese, English, and Simplified Chinese.

Download `PCNemu-kun_Setup_win-x64.exe` from the [latest release](https://github.com/kajid777/PCNemu-kun/releases/latest). Quit any running copy before installing. Choose the setup language, then launch PCNemu-kun from the Start menu.

Test mode is enabled by default. Check your schedule before disabling test mode. During blocked hours, the app gives you 60 seconds to save your work before locking Windows. Settings and usage data are retained when updating or uninstalling. The current installer is unsigned.

## 简体中文

PCNemu-kun 是一款 Windows 桌面应用，可以按星期设置电脑的禁用时段，查看当天的使用时间，并支持日语、英语和简体中文。

从[最新版本](https://github.com/kajid777/PCNemu-kun/releases/latest)下载 `PCNemu-kun_Setup_win-x64.exe`。安装前，请先退出正在运行的旧版本。选择安装语言，安装后从开始菜单启动 PCNemu-kun。

默认启用测试模式。请确认日程后再关闭测试模式。进入禁用时段后，应用会给予60秒保存工作，然后锁定 Windows。更新或卸载应用时会保留设置和使用记录。当前安装程序尚未进行数字签名。
