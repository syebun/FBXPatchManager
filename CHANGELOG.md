# Changelog

## [0.5.0] - 2026-12-07

### Added
- Editor: 出力FBXと元Prefabを指定してPrefabだけを生成する画面（Tools > FBX Patch Manager > Generate Prefabs、FBXの右クリック「Generate Prefabs from This FBX...」、Prefabの右クリック「Generate Prefabs for Another FBX...」）。元FBXはPrefabが参照しているFBXから自動で選ぶ（出力FBXと階層が近いもの。複数あれば選び直せる）。本ツールで適用していない出力FBXにも使える。適用記録のある出力FBXなら、記録の元FBXを優先し、パッチと候補を補い、生成物を記録に加える。

- Creator: Projectウィンドウの右クリック（Create > FBX Patch Manager > Patch Project）からパッチプロジェクトを作れるようにした。付けた名前を表示名にし、選択中のFBXを元FBXとして登録する。

### Changed
- Editor: パッチ管理画面と適用ウィザードを1つのウィンドウ（パッチ管理）にまとめた。左にパッチの一覧と状態、右に選んだパッチの適用画面を表示する。取り込み時・右クリック・インスペクターからは、このウィンドウでそのパッチを選んだ状態で開く。メニューの「Apply Wizard」は削除した。
- Editor: 別ファイル出力の既定フォルダを、パッチパッケージのあるフォルダにした。
- Creator: パッチプロジェクトのID欄を削除し、表示名をパッチのIDとして使うようにした（配布後に表示名を変えると別のパッチとして扱われる）。旧IDは旧形式の保管ファイルを探すためだけに読む。

## [0.4.0] - 2026-12-06

### Added
- Creator: 差分作成をC#で内蔵した（HDIFFSF20、zstd圧縮）。hdiffz.dllがなくても本パッケージだけでパッチを作れる。hdiffz.dllがあるときはそちらを優先する。作成は別スレッドで行い、進み具合の表示と中止ができる。

## [0.3.0] - 2026-12-06

### Changed
- Creator: 版の管理を「元FBX（ベース）」と「各版の改変FBX」を並べて指定する方式に変更。ビルドする版を選べ、古い版の改変FBXからの更新用差分と履歴をこの一覧から作る。ビルドごとの改変ファイルの保管（FBXPatchArchive）は廃止（取り込んだ既存差分の置き場としてのみ使う）。0.2.0のパッチプロジェクトは読み込み時に変換する。
- Creator: ビルドの出力先を、既定でパッチプロジェクトと同じフォルダにした。

## [0.2.0] - 2026-12-06

### Added
- Creator: パッチプロジェクト、hdiffz.dllによる差分作成、ビルド（試し当て・サイズ警告・版の検証）、改変ファイルの版ごとの保管と旧版からの更新用差分、既存差分の取り込み、テスト適用（M3）
- Editor: Prefab生成（Variant・多段Variant・ネスト・Unpack済み）、参照の付け替え、生成レポートと検査（M4）
- VRChat: Blueprint IDのクリア、瞼のブレンドシェイプ番号の付け直し、Visemeの確認（M5）
- Editor: 結果画面、パッチ管理画面、右クリックメニュー、Prefab生成と配布者向けの設定項目、バックアップ先の設定（M5）

## [0.1.0] - 2026-12-06

### Added
- Core: HDiffPatch単一圧縮ストリーム形式（HDIFFSF20）のC#実装、zstd展開、SHA-256、マニフェスト、.fbxpatch（ZIP）の読み書き、ベース検出、状態判定、適用記録（M1）
- Editor: .fbxpatchのScriptedImporter、取り込み時の自動表示、適用ウィザード、上書き／別ファイル出力、インポート設定の引き継ぎ、バックアップと元に戻す（M2）
