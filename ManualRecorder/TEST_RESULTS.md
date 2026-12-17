# テスト結果

## このLinux環境で実行済み

実行日: 2026-12-17

- 2026-12-17: Releaseビルド成功、警告0件・エラー0件
- 2026-12-17: ポータブルなコアテスト6件すべて成功
- 2026-12-17: `win-x64`自己完結型発行成功
- 生成確認済み: `publish/ManualRecorder.exe`（PE32+ Windows x86-64、約186MB）
- 2026-12-17: 文字・矢印のドラッグ配置変更後もReleaseビルド成功（警告0件・エラー0件）、コアテスト6件成功
- コアテストはLinux上に.NET 8ランタイムがないため、`DOTNET_ROLL_FORWARD=Major`で.NET 10ランタイムを使用
- 画像編集改善: `dotnet build ManualRecorder/ManualRecorder.sln -c Release` 成功。WPFサービスのUndo/Redo、履歴上限、マスキング復元、文字リサイズ、矢印端点変更を検証するWindows向けテスト4件を追加。
- 画像編集改善: コアテスト6件成功。WPFテストはLinuxに`Microsoft.WindowsDesktop.App 8.0`がないため実行不可（ビルドは成功）。`build.ps1`でWindows上のWPFテストを実行するよう設定。
- WPFの実際のマウス操作、画面表示、DPI挙動、Word出力との連携はこのLinux環境では未確認。Windowsでの手動確認が必要。

## 2026-12-17 テキストハンドル・ウィンドウ撮影修正

- 原因調査: ウィンドウ選択画面を閉じた直後、`DispatcherPriority.ApplicationIdle`だけを待ち、選択HWNDの座標を`CopyFromScreen`で取得していました。デスクトップ合成が残っている場合や別ウィンドウが重なった場合、その画面内容が撮影範囲に含まれる方式でした。
- 修正: 選択画面は`ShowDialog()`で表示し、選択時は`SelectedWindow`に結果を保持して`DialogResult = true`で閉じます。呼び出し側でWPFのRender優先度処理と`DwmFlush`を待機してから、保持したHWNDとPIDを使い`PrintWindow(PW_RENDERFULLCONTENT)`でウィンドウ単体を取得します。最小化・終了済み・保護対象・取得失敗ではエラーとして中止し、画面領域や全画面へのフォールバックはしません。キャプチャ処理はバックグラウンドタスクで実行します。
- Releaseビルド: 成功（警告0、エラー0）。
- コアテスト: 6件成功。
- WPF画像編集テスト: ビルド済み。LinuxにはWindowsDesktopランタイムがないため未実行。
- 未実施: Windows GUIでの6ハンドル表示・ドラッグ・Undo/Redo・Word出力確認、同一ウィンドウ20回連続撮影、複数ウィンドウの重なり、対象終了・最小化・保護ウィンドウ、範囲指定および全画面撮影の実機確認。`PrintWindow`を使う対象アプリの互換性と実際の撮影品質もWindows上で確認が必要です。

## 2026-12-17 WindowPicker の DialogResult エラー

- 原因: `WindowPickerWindow`は`ShowDialog()`で表示されていますが、選択イベントで先に`Hide()`を実行し、その後`DialogResult = true`を設定していました。WPFのモーダル表示状態が終了した後に結果を設定するため、例外が発生していました。
- 修正: 明示的な`Hide()`を削除し、選択結果を`SelectedWindow`へ保存した後、表示中のモーダルダイアログで`DialogResult = true`を設定して閉じます。呼び出し側はダイアログ終了後にRender処理と`DwmFlush`を待ってから撮影するため、非表示・合成待ちの仕様は維持します。キャンセルは`IsCancel`ボタンが`ShowDialog()`中に処理します。
- 検証: Releaseソリューションビルド成功（警告0、エラー0）、コアテスト6件成功（.NET 8ランタイム不在のため`DOTNET_ROLL_FORWARD=Major`で実行）。WPFテストはビルド成功、実行はLinux環境に`Microsoft.WindowsDesktop.App` 8.0がなく未実施。選択・キャンセル・連続撮影などのWindows GUI動作確認も未実施です。

現在の環境ではWindows上で動作するWPFアプリを直接起動できず、Inno Setupがないため`ManualRecorder_Setup.exe`は未生成です。Windows固有のスクリーンショット、ショートカット、インストール、アンインストールは未実施です。

## 手動テスト（Windowsで実施）

ダミーウィンドウとダミー画像を使用して次を確認してください。

1. アプリ起動
2. 新規作成
3. アクティブウィンドウ撮影
4. 範囲指定撮影とキャンセル
5. 全画面撮影の無効/有効確認
6. プレビュー
7. 不透明マスキング
8. 赤枠、矢印、文字、切り抜き
9. Undo/Redo
10. 手順登録、削除、並び替え
11. 説明編集と画像再編集
12. プロジェクト保存と再読込
13. 日本語ファイル名でのWord生成
14. 外部通信がないことをファイアウォールまたはプロセス監視で確認
15. 通常のキー入力が保存されないことを確認
16. インストールとアンインストール
17. アンインストール後もユーザーマニュアルが残ることを確認
