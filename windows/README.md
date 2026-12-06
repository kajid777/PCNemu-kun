# PCNemu-kun for Windows

v1.1.0から、小さい画面（720×630 DIP）をWindowsの公式版に採用しました。従来の縦横それぞれ2/3のサイズで、ホーム・スケジュール・設定の機能を利用できます。文字と入力欄は縮小した画像に焼き込まず、画面の解像度で描画します。額縁の47個のZは無地の青と立体的な陰影を使い、ウィンドウの外周とボタンの輪郭に沿ったクリック範囲を維持しています。

v1.1.1の「残り利用時間」は、次の有効な使用禁止時間までを時間・分で表示します。現在が禁止時間中なら0時間00分、設定がなければ「制限なし」です。1分未満の端数は切り上げます。表示は保存済みのスケジュールを基準にし、テストモードや「今日だけ停止」でも確認できます。

[Windows最新版のインストーラー](https://github.com/kajid777/PCNemu-kun/releases/latest)から `PCNemu-kun_Setup_win-x64.exe` をダウンロードしてください。日本語・English・简体中文に対応しています。必要な.NETランタイムと画像・効果音は同梱されています。

## ビルド

Windows x64、.NET 10 SDK、Inno Setup 6.7以降を使用します。

```powershell
./windows/build.ps1
```

Inno Setupを別の場所へ配置している場合は `-InnoCompiler 'C:\path\to\ISCC.exe'` を指定します。`windows/out/distribution` にインストーラーと `SHA256SUMS.txt` を生成します。

アプリ単体を発行する場合:

```powershell
dotnet publish windows/PCNemuNemu/PCNemuNemu.csproj -c Release -r win-x64 --self-contained true -o windows/out/publish
```

## 確認

```powershell
dotnet run --project windows/PCNemuNemu.Tests -c Release
dotnet run --project windows/PCNemuNemu.WpfTests -c Release
```

テストは専用の一時データベースで実行します。実際のWindowsロックや自動起動登録は実行しません。WPFテストでは3画面・3言語、入力欄とボタンの反応位置、監視状態の表示を確認し、実行ファイルの隣の `compact-ui-screenshots` に画面を保存します。

利用者の設定と利用時間は `%LOCALAPPDATA%\PCNemuNemu\pcnemunemu.db` に保存します。インストーラーの更新後も引き継ぎます。初期状態はテストモードです。スケジュールを確認してから実ロックを有効にしてください。
