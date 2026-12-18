# Manual Recorder

WPF/.NET 8による、ユーザー操作時だけスクリーンショットを取得するWindowsマニュアル作成ツールです。安全重視モードのみを実装し、キーボード入力・マウス操作・クリップボード・画面の常時監視を行いません。

## 技術構成

- C# / WPF / MVVM
- .NET 8 `win-x64`
- DocumentFormat.OpenXml（Microsoft Word `.docx`生成）
- System.Drawing.Common（スクリーンショット取得）
- Windows Media Foundation（MP4/H.264映像録画、Windows標準コンポーネント）
- Windows.Media.Ocr（Windowsの言語パックを使うローカルOCR）
- JSON + プロジェクト単位のPNGファイル
- 画像編集画面からPNG/JPEG等を挿入し、複数レイヤーの位置・サイズ・重なり順をプロジェクト内に保存できます。Word出力では合成画像を1枚として配置します。
- PyInstallerではなく.NET自己完結型発行
- Inno Setupによるユーザー単位インストール
- GitHub Actions Windowsランナーによるビルド

## セキュリティ

- 撮影は撮影ボタンまたは明示的に有効化したショートカットだけで開始します。
- 低レベルキーボードフックやキー入力保存は使用しません。
- `RegisterHotKey`で固定の`Ctrl+Shift+F9`のみ登録します。
- アクティブウィンドウ撮影ではウィンドウ一覧から明示選択でき、選択が不明な場合は安全に中止します。
- 選択ウィンドウの撮影は保持したHWNDを使う`PrintWindow`方式です。重なった他ウィンドウや選択画面を画面領域からコピーしません。対象が保護・最小化・終了済み、またはキャプチャ非対応の場合は撮影を中止し、画面全体へ切り替えません。
- 撮影失敗時は全画面へ自動切り替えしません。
- 画面録画は利用者が対象を選び、録画開始を明示した場合のみ実行します。ウィンドウ録画は選択したHWNDを固定し、対象が閉じられると停止します。音声、キーボード入力、クリップボードは記録しません。停止後は一時領域のMP4を再生確認してから利用者指定先へ保存します。
- 画面録画はWindows GDIの画面キャプチャとMedia Foundation Sink Writerでローカル処理します。映像エンコードはH.264、15fps/30fps、低/標準/高のビットレート設定です。MediaFoundation.NETのBSDライセンス通知はインストール先の`THIRD_PARTY_NOTICES.md`に含まれます。
- 取得画像は承認前にプロジェクトへ保存しません。
- マスキングは不透明な単色塗りつぶしです。承認済みの再生成PNGだけをプロジェクトとWordへ保存します。
- 設定は `%LocalAppData%\Manual Recorder`、プロジェクトは利用者指定フォルダーへ保存します。
- 外部通信、クラウドAPI、自動更新、テレメトリを実装していません。

## ソースからの実行

Windows 10/11にVisual Studio 2022または.NET 8 SDKを用意します。

```powershell
cd ManualRecorder
dotnet restore .\ManualRecorder.sln
dotnet run --project .\src\ManualRecorder\ManualRecorder.csproj
```

利用者向けのビルド:

```powershell
cd ManualRecorder
.\build.ps1
```

Inno Setup 6が必要です。生成物は次の通りです。

- `publish\ManualRecorder.exe`
- `dist\ManualRecorder_Setup.exe`

## Windowsでのビルド

GitHub Actionsで「Manual Recorder Windows build」を手動実行し、`ManualRecorder-Windows` Artifactをダウンロードします。

## 使用方法

1. 「新規作成」を押し、マニュアル名を入力します。上部の操作はプロジェクト操作と手順追加などの役割ごとにまとまっています。
2. 撮影方式を設定し、必要に応じてショートカットを有効化します。
3. 「撮影して手順追加」を押します。
4. アクティブウィンドウを撮る場合はウィンドウ一覧から対象を選びます。
5. プレビューでマスキング、赤枠、切り抜きを行います。編集モードを選ぶと、その操作方法が画面上部に表示されます。「OCRで文字を読み取る」ではマスキング後の画像をローカルで解析します。認識結果から文字を選び、操作・対象種類を指定して説明候補を作成します。入力値欄は「文字を入力する」操作のときだけ表示され、確認文字は任意です。候補は確認・修正してから反映できます。日本語・英語のWindows OCR言語パックが必要です。文字は文字モードで画像をクリックして追加し、選択枠をドラッグして移動、四隅でフォントと縦横比を保って拡大・縮小、上下中央で高さだけ、左右中央で幅だけを変更、ダブルクリックで編集できます。矢印は矢印モードで始点からドラッグして描き、半透明プレビューを確認してから確定します。矢印の先端は短めで、選択した矢印は移動・端点変更・削除ができます。
6. 操作説明・補足・注意事項を入力し、「手順として登録」を押します。
7. 左側の一覧で選択、削除、上下移動、説明編集、画像再編集を行います。
8. 「保存」でJSONとPNG付きプロジェクトを保存します。
9. 「マニュアル生成（Word）」で`.docx`を出力します。

アンインストール時、ユーザーが作成したマニュアルやプロジェクトは削除しません。

## テスト

```powershell
dotnet test .\tests\ManualRecorder.Tests\ManualRecorder.Tests.csproj
dotnet test .\tests\ManualRecorder.Wpf.Tests\ManualRecorder.Wpf.Tests.csproj
```

Windows向けビルドスクリプトは、ポータブルなコアテストとWPF画像編集サービスのテストを両方実行します。手動確認項目と実行可能範囲は[TEST_RESULTS.md](TEST_RESULTS.md)、操作手順は[USER_GUIDE.md](USER_GUIDE.md)を参照してください。
