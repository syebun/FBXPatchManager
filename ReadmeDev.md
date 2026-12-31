# FBX Patch Manager（開発者向け）

利用者・配布者向けの使い方は [README.md](README.md) を見てください。このファイルは、構成と開発のための情報です。

改変したFBX・テクスチャを「元ファイルとの差分（パッチ）」として配布し、利用者側で数クリックで適用するためのUnityエディタ拡張です。
差分はCOCOToolsと同じHDiffPatchの形式（単一圧縮ストリーム、zstd）で、COCOToolsで作った差分も取り込めます。PNGのテクスチャには、画像専用の形式（FPMIMG10）も使います。

## 動作環境

- Unity 2022.3（VRChat推奨の2022.3.22f1で確認）
- VRChat SDK（com.vrchat.base）が入ったプロジェクト
  - zstd展開に使うZstdSharpが参照する `System.Runtime.CompilerServices.Unsafe` は、VRChat SDK同梱のものを使います。
- 差分の作成（配布者向け）は内蔵のC#実装（`Core/HDiff`、`ManagedDiffCreator`）で行います。Windowsで `hdiffz.dll` が見つかればそちらを優先します（`HDiffzNativeCreator`、[FpmOrder(0)]。内蔵は[FpmOrder(100)]）。

## 使い方（利用者）

1. 元アバターなど、パッチの元になる商品をプロジェクトに導入します。
2. `.fbxpatch`（テクスチャは `.texpatch`）ファイルをProjectウィンドウへドラッグ＆ドロップします。
3. 開いたパッチ管理ウィンドウ（右側が選んだパッチの適用画面）で内容を確認し、「適用」を押します。
   - 「元のFBXを上書き」：元FBXの中身を置き換えます（.metaとGUIDはそのまま）。上書き前のファイルは `FBXPatchBackups/` に保存されます。
   - 「別ファイルとして出力」：新しいFBXを作ります。続けて、元のPrefabと同じ構成で新しいFBXを参照するPrefabを生成できます（元のPrefabは変更しません）。
4. 適用したパッチは同じウィンドウ（`Tools > FBX Patch Manager > Patch Manager`）の左の一覧に出て、選ぶと更新・元に戻す・Prefab生成ができます。

FBXやテクスチャを右クリックして `FBX Patch Manager > Find Patches for This File` を選ぶと、そのファイルに当てられるパッチを探せます。

`FBXPatchBackups/` はGitなどの管理対象から外してください。

## 使い方（配布者）

1. Projectウィンドウの右クリック `Create > FBX Patch Manager > Patch Project`（または `Tools > FBX Patch Manager > New Patch Project`）でパッチプロジェクト（配布しない台帳）を作ります。ファイル名が表示名（=ID）になり、選択中のFBXは元FBXとして登録されます。
2. 基本情報を入力し、次の2つを登録します。
   - 元FBX（ベース）：元アバターなどに入っている改変前のFBX。元商品の版ごとに登録できます。COCOToolsの差分があれば「既存の差分を取り込む」で登録できます。
   - 版と改変FBX：パッチの版（例 1.0.0、1.1.0）ごとに、その版の改変FBXを指定します。
3. 「ビルド」を押すと、選んだ版（既定は最新版）の改変FBXを出力とし、元FBXと、それより古い版の改変FBXからの差分を作って試し当てし、`{id}_{version}.fbxpatch`（テクスチャは `.texpatch`） にまとめます。出力先は既定でパッチプロジェクトと同じフォルダです（「出力フォルダ」で変えられます）。
4. 「テスト適用」で、利用者と同じ手順（別ファイル出力とPrefab生成）を `Assets/FBXPatchManagerTest/` で確かめられます。

古い版の改変FBXからの差分があると、利用者は旧版の出力から新しい版へ直接更新できます。ビルドした版は改変FBXのハッシュを記録し、同じ版番号で中身の違うビルドを防ぎます。

## 構成

| フォルダ | アセンブリ | 内容 |
| --- | --- | --- |
| Core/ | jp.syebun.fbx-patch-manager.core | Unity非依存の処理（差分の展開、マニフェスト、ハッシュ、検出、状態判定）。画像専用の差分は Core/ImageDiff/（unsafeを使う） |
| Editor/ | jp.syebun.fbx-patch-manager.editor | 取り込み、適用、Prefab生成、パッチ管理ウィンドウ（一覧＝PatchManagerWindow、適用画面＝ApplyPanel）、設定 |
| Editor.Creator/ | jp.syebun.fbx-patch-manager.editor.creator | 配布者向け（パッチプロジェクト、差分の作成、ビルド、テスト適用） |
| Editor.VRChat/ | jp.syebun.fbx-patch-manager.editor.vrchat | VRChat向けの補正（Blueprint ID、瞼のブレンドシェイプ番号）。VRChat SDKがあるときだけ有効 |
| Tests/ | *.tests | EditModeテスト |

機能の追加は、インターフェースを実装したクラス（引数なしのコンストラクタ付き）を追加するだけで、`FpmServices` が自動で登録します。実行順は `[FpmOrder]` で決めます。

| インターフェース | 役割 |
| --- | --- |
| `IDiffApplier` / `IDecompressor` | 差分の形式と圧縮方式 |
| `ITargetHandler` | ターゲットの種別（fbx、texture） |
| `IPrefabGenerationStrategy` | 元Prefabの種類ごとの生成方式 |
| `IPrefabFixup` / `IReportCheck` | Prefab生成の補正と検査 |
| `IDiffCreator` | 差分の作成（配布者） |

## 画像専用の差分（Core/ImageDiff）

| クラス | 役割 |
| --- | --- |
| `ImageDiffCreator` / `ImageDiffApplier` | 作成と適用の入口。適用は `IDiffApplier` として、差分の先頭の型タグ（`FPMIMG10`）で選ばれる |
| `ImageDiffHeader` | ヘッダの読み書き |
| `ImageModel`、`MixingNetwork`、`BinaryCoder`、`ModelTables` | 元の画像を手がかりに画素を符号化するモデル（可逆）。符号化と復号で同じ処理を通る |
| `PngReader` | PNGを画素（RGBA 8bit）まで展開する |
| `PngWriter`、`DeflateEncoder`、`HuffmanCode` | PNGの書き出し。どの環境でも同じバイト列になる |
| `ParallelWork`、`NativeBuffer` | 別スレッドでの実行と、大きなメモリの管理 |

出力ファイルのハッシュを照合に使うため、次の2つは変えないでください（`Format_NeverChanges` と `WriterOutput_NeverChanges` のテストが見張っています）。

- **差分の形式（モデル）**：変えると、配布済みの差分を読めなくなります。変えるときは `ImageDiffHeader.ModelVersion` を上げ、これまでの版も読めるように残します。
- **PNGの書き出し**：変えると、出力のハッシュが配布済みのパッチと合わなくなります。変えるときは `PngWriter.CurrentVersion` を上げ、これまでの版の動きも残します（古い版の出力を作り直すのにも使います）。

計算はすべて整数で行い、浮動小数点は使いません（環境によって丸めが変わるのを避けるため）。

## 開発者向け

実データを使うテストは、`UserSettings/FBXPatchManager/LocalFixtures.json` がある場合だけ実行されます（リポジトリには含めません）。
`old` に `@case:名前` と書くと、そのケースの出力をベースにします。`prefab` を書くと、Prefab生成の結合テストもその元FBXで動きます。

```json
{
  "cases": [
    { "name": "orig->v2.0", "old": "Assets/.../body.fbx", "diff": "Assets/.../v2.0.hdiff", "expectedSha256": "<64桁>" },
    { "name": "v2.0->v2.1", "old": "@case:orig->v2.0", "diff": "Assets/.../v2.1_update.hdiff", "expectedSha256": "<64桁>" }
  ],
  "prefab": { "original": "Assets/.../body.fbx", "outputCase": "orig->v2.0" }
}
```

ツールの版は `package.json` の `"version"` だけで管理します。`ToolInfo.Version` は、エディタの起動時（スクリプトの再読み込みごと）にPackageManagerの情報から設定され、それより前に使われたときはプロジェクトの `Packages/` と `Library/PackageCache/` から `package.json` を探して読みます。版を上げるときは `package.json` と `CHANGELOG.md` を書き換えてください。
