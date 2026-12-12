# 配布先の記録

TekuTeku Hex Editor を公開・申請した場所と、その状況。公開や申請をしたら、その都度このファイルを更新する。
配布先は、同じ作者の TekuTeku File Merge の記録 (`hiro5791/FileMerge` の `docs/DISTRIBUTION.md`) に合わせる。

最終更新: 2026-12-12

## 公開済み

| 場所 | URL | 公開日 | メモ |
| --- | --- | --- | --- |
| GitHub Releases | <https://github.com/hiro5791/HexEditor/releases/tag/v0.1.0> | 2026-12-12 | 0.1.0。インストーラ版とポータブル版 (x64・arm64)。ほかの配布先がこのファイルにリンクするので、リリースとタグを消さない。 |
| Microsoft Store | <https://apps.microsoft.com/detail/9NF82B7DTVZC> | 2026-12-12 | 0.1.0。2026-12-11 にパートナー センターから提出 (23 言語) し、翌日に審査を通った。 |
| SourceForge | <https://sourceforge.net/projects/tekuteku-hex/> | 2026-12-12 | GitHub のリリースを自動で取り込む (GitHub Integration の webhook)。説明は英語、画像は 3 枚。ロゴはアプリのアイコン (256×256)。 |
| GitHub のプロフィール | <https://github.com/hiro5791> | 2026-12-12 | `hiro5791/hiro5791` の README の表 (英語・日本語) に載せた。 |
| tekuteku.online | [日本語](https://tekuteku.online/2026/09/19/%e8%87%aa%e4%bd%9c%e3%82%a2%e3%83%97%e3%83%aa%e3%81%a8%e3%83%84%e3%83%bc%e3%83%ab/)、[英語](https://tekuteku.online/en/2026/09/20/my-apps-and-tools/) | 2026-12-12 | 「自作アプリとツール」のページに載せた。 |
| Portable Freeware Collection | <https://www.portablefreeware.com/forums/viewtopic.php?t=26982> | 2026-12-12 | 掲示板「Portable Freeware Submission」への投稿 (利用者名 Hiroyura)。一覧への掲載はまだ。質問や指摘が来たら、このトピックで答える。 |

## 申請済み (結果待ち)

| 場所 | 申請日 | 方法 | 次に起きること |
| --- | --- | --- | --- |
| winget | 2026-12-12 | `microsoft/winget-pkgs` への PR <https://github.com/microsoft/winget-pkgs/pull/504091> (識別子 `hiro5791.HexEditor`、0.1.0)。最初の版なので手動 ([PKG-27](spec/10-packaging.md)) | 自動の検査は合格 (2026-12-12)。担当者 (ボランティア) の承認待ち。取り込まれると `winget install hiro5791.HexEditor` で入る。質問や指摘が来たら PR で答える。 |
| AlternativeTo | 2026-12-12 | サイトのフォームから申請 (無料の審査)。似たアプリは HxD、ImHex、010 Editor、WinHex | 審査待ち。承認されるまで、ページは申請した本人にしか見えない。無料の審査は数千件待ちで、時期は約束されていない (有料の優先審査は使っていない)。URL は <https://alternativeto.net/software/tekuteku-hex-editor/>。 |
| Vector | 2026-12-12 | 作者 PA051551、ソフト SE530296、ファイル PS793755 = `HexEditor-0.1.0-x64.zip` (121,080,055 バイト、MD5 0e69b5d1a0bb44cb0785cfee2793e73a)。GitHub の x64 ポータブル版 0.1.0 の `README.txt` だけを、取り扱い種別・動作環境・連絡先を足したものに替えた | 「公開依頼中」。確認に 5 営業日ほどかかる。画像は 3 枚 (日本語の画面) を登録した。 |
| 窓の杜 | 2026-12-12 | 開発者用のアドレスから、編集部に紹介のメールを送った (日本語) | 返信や掲載があれば記録する。掲載されるかは編集部が決める。 |
| MajorGeeks | 2026-12-12 | 開発者用のアドレスから、紹介のメールを送った (英語) | 2026-12-12 に「確認するが、少し時間がかかるかもしれない」と返信があった。掲載されるかは先方が決める。 |
| FileHorse | 2026-12-12 | [問い合わせフォーム](https://www.filehorse.com/contact/)から、[申請の案内](https://www.filehorse.com/submit/)にある項目を書いて送った (0.1.0 のインストーラ版とポータブル版のリンク) | 担当者の試用と VirusTotal の検査がある。時期は示されていない。 |
| Uptodown | 2026-12-12 | 開発者用のページ (組織 Hiroyura)、アプリ ID 1001012861。GitHub の x64 インストーラ版 0.1.0 の URL、英語の説明、画像 3 枚。分類は Disc/Files | 「Pending revision」(編集部の確認待ち)。数日かかる。[掲載の基準](https://support.uptodown.com/hc/en-us/articles/360052792972)で断られた場合、同じ内容での再審査はない。 |

## 候補から外した場所

- Ninite、Neowin、gHacks (File Merge でも外した)。
- Softpedia: [申請ページ](https://www.softpedia.com/user/submit.shtml)に、AI (LLM) が書いたコードを含むアプリは受け付けないと書かれ、「AI の書いたコードなし」の確認が必須 (2026-12-12 に確認)。このアプリは条件に合わないので申請しない。

## 申請するときの注意

- 説明書のない zip は Vector などで断られる。ポータブル版の zip には `README.txt` (英語と日本語) と `LICENSE.txt` が入っている。
- Vector の[ファイル掲載基準](https://www.vector.co.jp/for_authors/upload/standard.html)は、説明書に概要・連絡先・取り扱い種別・動作環境・インストールとアンインストールの方法を求める。0.1.0 の `README.txt` には連絡先・取り扱い種別・動作環境がなかったので、足した。
- Vector の[画像](https://www.vector.co.jp/info/web_form/help_08_screenshot.html)は 3 枚まで、800×800 以内、200KB 以内、JPEG・GIF・PNG。Store 用の 1920×1080 の PNG は断られるので、800×450 の JPEG に縮めた。
- ファイルを選ぶときは、ファイル名を最後まで確かめる (x64 と arm64、版の番号)。
- 断られたときは、推測で直さず、先にその配布先の公式の説明を読む。
