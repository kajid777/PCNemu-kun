# PCNemu-kun for Windows

通常サイズ（1080×945 DIP）のWindows版のソースです。v1.0.1では額縁に散りばめたZの手描き風のまだら模様を除去し、無地の青と立体的な陰影を使っています。47個のZの位置・形状とウィンドウの外周を維持しています。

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

テストは専用の一時データベースで実行します。実際のWindowsロックや自動起動登録は実行しません。

利用者の設定と利用時間は `%LOCALAPPDATA%\PCNemuNemu\pcnemunemu.db` に保存します。インストーラーの更新後も引き継ぎます。初期状態はテストモードです。スケジュールを確認してから実ロックを有効にしてください。
