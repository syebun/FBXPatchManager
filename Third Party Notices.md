# Third Party Notices

## HDiffPatch

`Core/HPatch/` の差分適用処理は、HDiffPatch（https://github.com/sisong/HDiffPatch）の
単一圧縮ストリーム形式（HDIFFSF20）の適用処理をC#へ移植したものです。

MIT License — Copyright (c) 2012-2024 housisong

## ZstdSharp

`Plugins/ZstdSharp.dll`（ZstdSharp.Port 0.9.1）を同梱しています。
https://github.com/oleg-st/ZstdSharp

MIT License — Copyright (c) Oleg Stepanischev

## HDiffPatch

差分の形式（HDIFFSF20）は HDiffPatch（MIT License — Copyright (c) 2012-2024 housisong）のものです。
本パッケージの差分の適用と作成は、その形式に合わせてC#で書いたもので、HDiffPatchのコードやDLLは含みません。
配布者向けの差分作成では、利用者のプロジェクトに `hdiffz.dll`（COCOToolsなど）があれば、実行時に読み込んで使います。
