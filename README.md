# Steamworks Auto Press (SteamAutoPress) 1.2.2

Plays the Steamworks in Seliana for you. It presses the right key in every round, skips the jackpot movie and starts the next run. Its fast mode plays about ten times as fast as pressing by hand. The fuel multiplier can be changed too (default 10x, from 1x to 1000x).

## What it does

Plays the Steamworks minigame in Seliana for you.

- It gives the game the right key at each step, so every round gets 3 hits.
- It skips the jackpot movie (`SkipResults`) and, if there is enough fuel, starts the next run of rounds after a jackpot (`AutoRestart`).
- The fast mode (on by default) shortens the game's waits and plays about ten times as fast as pressing by hand. In a test on the author's PC (about 110 to 130 frames a second) it played 2246 rounds in about 4 minutes 17 seconds, about 525 rounds a minute on average. In that test it used about 156,500 stored fuel, until too little was left for another round. By hand, the same amount would take over 40 minutes. A normal round takes about 9 frames, so the pace depends on your frame rate.
- With the fuel multiplier at its default (10x), a round costs and gives the same as by hand. The game always gives the rewards itself; the mod never writes rewards, fuel or save data (with another multiplier it changes only the game's multiplier table).
- Fuel multiplier (`FuelMultiplier`, default 10x, from 1x to 1000x): with the game's x10 fuel chosen, rounds are played at this multiplier instead of 10x. The fuel of a round and the item counts of a normal round grow by this multiplier, and a jackpot gets more draws (2 x this + 8). On the author's PC a 1000x jackpot (2008 draws) took about 8 seconds.

## Requirements

- Monster Hunter: World: Iceborne (PC / Steam), game version 15.23 (build 421810).
- SharpPluginLoader 2.0.0 (https://github.com/Fexty12573/SharpPluginLoader) and the .NET 8 runtime. With another version of SharpPluginLoader some features may switch themselves off.

## Installation

1. Install SharpPluginLoader 2.0.0 first.
2. Extract the zip into the game folder (the folder that contains `MonsterHunterWorld.exe`), so that `nativePC\plugins\CSharp\SteamAutoPress\SteamAutoPress.dll` exists.
3. The config file `nativePC\plugins\CSharp\SteamAutoPress\SteamAutoPress.json` is created on the first start. Edit it while the game is closed.

## Usage

- At the Steamworks, press `Ctrl+End` (`ToggleKey`) to turn it on, and again to turn it off. It starts pressing at the first key of the next round. The key also works while the chat input is open.
- By default it is off at every game start. While it is on, a small status text shows near the top left of the screen.
- If you press a key yourself in a round, that round is left to you.
- It turns itself off and shows why when you leave the Steamworks, when the fuel runs out, and in a few other cases (see "Known issues"). Press `Ctrl+End` to go on.
- When an event or a dialog appears after a result, it presses nothing; go on by hand.
- `F5` opens the settings menu: switch it on or off during play, and switch the fast play with one tick box: it sets skipping the jackpot movie (`SkipResults`) and the six parts of the fast mode (`FastWaits` and the others) together. Like `Ctrl+End`, the on/off switch lasts for the current session only. The fuel multiplier can be changed with a slider too; the slider value is not remembered, and each game start begins with `FuelMultiplier` in the settings file.

## Settings

`FastWaits`, `FastJackpot`, `FastEvents`, `FastResult`, `FastPopups` and `FastTalk` are the parts of the fast mode and work only while the mod is on; set all six to `false` to press without the fast mode.

| Setting | Default | Description |
|---|---|---|
| `Name` | `"SteamAutoPress"` | Config name used by SharpPluginLoader. Do not change. |
| `Version` | `"1"` | Config-format field, not the mod version. Leave it as it is. |
| `Enabled` | `false` | `true`: on from every game start. `ToggleKey` switches it for the session only and does not save it. |
| `ToggleKey` | `"Ctrl+End"` | Key that turns it on and off: `End`, `Home`, `Insert`, `Delete`, `PageUp`, `PageDown`, `Pause`, `ScrollLock`, `PrintScreen`, `Apps`, `F1` to `F12`, `NumPad0` to `NumPad9`, or a letter or digit, optionally with `Ctrl+`, `Shift+` or `Alt+` in front. `""` means no key. SharpPluginLoader writes the `+` as `\u002B` in the file; both forms work. |
| `SkipResults` | `true` | Skip the jackpot movie after a round the mod pressed. |
| `AutoRestart` | `true` | Start the next run of rounds after a jackpot, if there is enough fuel. |
| `WriteLog` | `false` | Write the mod's own log to `nativePC\plugins\CSharp\SteamAutoPress\logs\`. With `false` no log file or folder is created. |
| `ShowStatus` | `true` | Show the status text while it is on, and the reason for a few seconds after it stops. |
| `Language` | `"en"` | Language of the status text: `"en"` English, `"ja"` Japanese. |
| `FastWaits` | `true` | Shorten the game's six waits around the keys. While they are short, rounds you press by hand are faster too. |
| `FastWaitSeconds` | `0` | Length of those waits in seconds, `0` to `0.25` (values outside are clamped). No wait gets longer than the game's own. |
| `FastJackpot` | `true` | No 1 s wait before a jackpot or a bonus-time change, jackpot draws every `FastDrawSeconds`, the jackpot movie skipped at once, a short wait before the restart. |
| `FastDrawSeconds` | `0` | Time between two jackpot draws in seconds, `0` to `0.4` (values outside are clamped; the game's is 0.4). `0` means one draw per frame. |
| `FastEvents` | `true` | Do not wait for the hunter's action at a bonus-time change, nor for the 3 s notices. |
| `FastResult` | `true` | End the three short result animations at once. |
| `RewardPopupLimit` | `1` | Guard against a game crash: the key that ends a round (and, with `FastWaits` or `FastJackpot`, the next jackpot draw) waits while more than this many rewards wait for a pop-up. `0` to `8` (values outside are clamped). Larger values do not make it faster. |
| `FastPopups` | `true` | Show a new reward pop-up for `PopupSeconds` instead of 10 s (jackpot items: half of it instead of 5 s), only while `FastWaits` or `FastJackpot` is in use. The item names flash by and can hardly be read; the items still go into your box. With `false` you can read them, but the rounds come in bursts with pauses of about 3 s. |
| `PopupSeconds` | `0.5` | How long a new reward pop-up is shown with `FastPopups`, in seconds, `0.25` to `10` (values outside are clamped). Larger values are easier to read but can make the rounds slower. |
| `FastTalk` | `true` | Keep giving the keys during the short camera (about 2.5 s) at the start of a bonus time, while that camera is the only reason the screen takes no key. The key that ends a round that could reach a jackpot still waits for the camera to end. |
| `EvenRounds` | `false` | With `FastWaits` in use: give the key that ends a round at an even pace instead of bursts and pauses, at about the same speed. With `FastPopups` and the default `PopupSeconds` it has no effect; with a larger `PopupSeconds` it spaces the rounds out too. |
| `FuelMultiplier` | `10` | With the game's x10 fuel chosen, the multiplier used instead of 10 while the mod is on, `1` to `1000` (values outside are clamped). Fuel per round is 10 x this; the items of a round and the jackpot draws (2 x this + 8) grow with it. Set back to 10 when the mod turns off or leaves the Steamworks. Above 18, depending on the Steamworks rewards (more than 36 different jackpot items in a reward table), it is held at 18 for the session; the status text says so. |
| `QuietRankSixDraws` | `true` | With a multiplier above 10 written by the mod, the jackpot's King Armor Sphere draws show no pop-up and play no sound, so the jackpot ends faster. The items are given as usual. |

## Settings menu (F5)

- Press `F5` in the game to open the settings menu. It is built into this mod, so there is nothing else to download.
- The menu lists all SharpPluginLoader mods you have installed. Most mods by LoneWolfYamamoto can be switched on and off and set up there while you play.
- With several of these mods installed, there is still only one menu.
- The menu starts in English and can be switched to Japanese. The language also applies to the settings screens of the mods. Its key (`MenuKey`), its language and the values you change are kept in `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json`. Mods with a settings screen of their own keep their settings in their own json file.
- A value you changed in the menu is used again at the next start, even if you edit the mod's config file. To change it, use the menu again, or delete `ModMenuSettings.json` while the game is closed.

## Multiplayer

- The mod sends nothing over the network. The Steamworks rewards are only yours, and the fast mode changes only the timing of your own minigame and its screen.
- It works the same way alone and with other hunters around.

## Known issues

- **Fuel.** When the natural fuel is short it also uses your stored fuel, and it goes on while there is fuel for a round. With the fast mode the fuel goes about ten times as fast as by hand. With a higher `FuelMultiplier` a round uses that much more fuel (10,000 a round at 1000x). The game takes the fuel of the next round right after each result, so when you turn the mod off or it stops, that round's fuel is not given back. Cancel that round at its first key to get it back.
- Items beyond 9999 in your item box are turned into money by the game at their sell price, as with the game's own x10.
- It stops before the list of items received in one visit (room for 44 different items) could overflow, because a 45th different item triggers a bug in the game. Leave the Steamworks and enter it again to clear the list and go on.
- If, when it stops, the status text warns that starting the next run may crash the game, do not start the next run.
- With the fast mode, the screen's animations and sounds follow each other very fast.

## Works well with

- **MeldTicket40** (uses up to 40 melding tickets at once and receives the appraisal box results for you): together they cut down two repetitive jobs in the base, the Steamworks and melding.

## Compatibility

- Do not use it together with AutoSteamApp or any other Steamworks auto-player: both would press keys in the same rounds.

## Uninstallation

Close the game and delete the folder `nativePC\plugins\CSharp\SteamAutoPress`. When you have removed all mods by LoneWolfYamamoto, you can delete the folder `ModMenuSettings` too.

## Disclaimer

- This is an unofficial mod. It is not affiliated with Capcom or Nexus Mods. Monster Hunter is a trademark of Capcom Co., Ltd.
- The mod reads and writes values in the game's memory while the game runs. Back up your save data and use it at your own risk.
- The software is provided "as is", without warranty of any kind (see `LICENSE`). The author is not responsible for any damage resulting from its use.

## Credits

- SharpPluginLoader by Fexty (MIT License): https://github.com/Fexty12573/SharpPluginLoader
- AutoSteamApp ("Automatic Steam Works"), a separate tool: the idea of this mod (pressing the keys, skipping the jackpot movie, starting again after a jackpot). No code from it is used.
- Dear ImGui and ImGui.NET (MIT License), which come with SharpPluginLoader: the status text.

## Building from source

1. Install the .NET 8 SDK.
2. Copy `SharpPluginLoader.Core.dll` from `<game>\nativePC\plugins\CSharp\Loader\` into a folder named `ref` next to `SteamAutoPress.csproj` (or pass the folder with `-p:SplRefDir=<folder>/`).
3. Run `dotnet build -c Release`. The plugin is written to `bin\Release\net8.0\SteamAutoPress.dll`.

## License

MIT License, Copyright (c) 2026 LoneWolfYamamoto. See `LICENSE` (`LICENSE.txt` in the zip).

Source: https://github.com/LoneWolfYamamoto/SteamAutoPress

## 日本語

**蒸気機関管理所の自動プレイと高速化**

セリエナの蒸気機関管理所を自動でプレイします。毎回正しいキーを入力し、大当たりの動画を飛ばして次の回を始めます。高速モードでは手で押すときの約 10 倍の速さで回ります。燃料の倍率も変えられます（初期値 10 倍、1〜1000 倍で変更可）。

### 概要

セリエナの蒸気機関管理所のミニゲームを自動でプレイします。

- 毎回正しいキーを入力するので、どの回も 3 つすべて当たります。
- 大当たりの動画をスキップし、燃料が足りていれば次の回を自動で始めます。
- 高速モード（初期値オン）では、ゲームの待ち時間を短くして、手で押すときの約 10 倍の速さで回します。作者の PC（毎秒約 110〜130 フレーム）で試したときは、約 4 分 17 秒で 2246 回、1 分に平均約 525 回でした。このとき備蓄燃料 約 156,500 を、1 回分に足りなくなるまで使っています。同じ量を手で押せば 40 分あまりかかる計算です。ふつうの 1 回は約 9 フレームで終わるので、速さはフレームレートで変わります。
- 燃料の倍率が初期値（10 倍）のときは、1 回の燃料と報酬は手で押すときと同じです。報酬はいつもゲームが渡し、MOD は報酬・燃料・セーブデータそのものは書き換えません（倍率を変えたときに書き換えるのは、ゲームの倍率の表だけです）。
- 燃料の倍率（初期値 10 倍、1〜1000 倍で変更可）：ゲームで燃料 10 倍を選んでいるとき、10 倍の代わりにこの倍率で回します。1 回の燃料と、ふつうの回の品の数が、この倍率で増えます。大当たりは抽選の回数が増えます（2 × 倍率 + 8 回）。1000 倍の大当たり（2008 回の抽選）は、作者の PC では約 8 秒で終わりました。

### 使い方

- 蒸気機関で `Ctrl+End` を押すとオン、もう一度押すとオフになります。オンにすると、次の回の最初のキーから押し始めます。チャット入力中に押しても切り替わります。
- 初期設定では、起動時は毎回オフです。オンの間は画面左上に状態を表示します。
- 自分でキーを押した回は、その回だけ手を出しません。
- 蒸気機関を出たときや燃料が足りなくなったときなどは、自動でオフになり、理由を表示します。続けるには `Ctrl+End` を押します。
- 結果のあとにイベントや確認画面が出たときは何も押さないので、手で進めてください。
- `F5` の設定メニュー：ゲームの途中で、オン/オフと、速く回す設定を切り替えられます。速く回す設定は 1 つのチェックで、大当たりの動画を飛ばす設定（`SkipResults`）と、高速モードの 6 つの部分（`FastWaits` など）をまとめて切り替えます。オン/オフは `Ctrl+End` と同じく、その起動の間だけです。燃料の倍率もバーで変えられます。バーの値は覚えず、起動のたびに設定ファイルの値から始まります。

### 主な設定

- `ToggleKey`（初期値 `"Ctrl+End"`）：オン/オフを切り替えるキーです。
- `Enabled`（初期値 `false`）：`true` にすると起動時からオンになります。
- `Language`（初期値 `"en"`）：`"ja"` にすると状態表示が日本語になります。
- `FastWaits`、`FastJackpot`、`FastEvents`、`FastResult`、`FastPopups`、`FastTalk`（どれも初期値 `true`）：高速モードの各部分です。6 つとも `false` にすると、高速モードなしで押します。
- `FastPopups`（初期値 `true`）：アイテム通知を短く表示するので、品名はほとんど読めません（アイテムはいつもどおりボックスに入ります）。`false` にすると品名が読めますが、回がまとめて進んでは約 3 秒止まるようになります。
- `FuelMultiplier`（初期値 `10`）：ゲームで燃料 10 倍を選んでいるとき、10 の代わりに使う倍率です。1〜1000 で決めます。1 回の燃料は 10 × この数です。MOD がオンの間だけ使い、オフにすると 10 に戻ります。19 以上は、蒸気機関の報酬の内容によっては、その起動の間 18 までになります（状態表示に出ます）。
- `QuietRankSixDraws`（初期値 `true`）：倍率が 10 より大きいとき、大当たりの王鎧玉のアイテム通知と音を出さず、大当たりを速く終えます。アイテムはいつもどおりボックスに入ります。
- `FastDrawSeconds`（初期値 `0`）：大当たりの抽選の間の待ち（秒）です。0〜0.4 の範囲で指定します。`0` は 1 フレームに 1 回の抽選です（ゲームは 0.4）。

全設定は上の英語の Settings の表にあります。

### マルチプレイ

- 通信はしません。報酬は自分だけのもので、高速モードが変えるのも自分のミニゲームと画面のタイミングだけです。
- 一人のときも、ほかのハンターがいるときも、同じように動きます。

### 注意点

- 燃料：自然発生燃料が足りないと備蓄燃料も使い、燃料が 1 回分ある間は続けます。高速モードでは手で押すときの約 10 倍の速さで減ります。ゲームは結果のあとすぐ次の回の燃料を取るので、オフにしたときや MOD が止まったときも、その回の燃料は戻りません。その回を最初のキーのところで取り消すと戻ります。燃料の倍率を上げると、1 回に使う燃料も同じ倍率で増えます（1000 倍なら 1 回 10,000）。
- アイテムボックスで 9999 個を超えた分は、ゲームが売値でお金に換えます（燃料 10 倍のときと同じです）。
- 入手アイテムの一覧（1 回の滞在で 44 種類まで）があふれそうになると止まります。45 種類目でゲームの不具合が起きるためです。蒸気機関を出て入り直すと一覧が空になり、続けられます。
- 止まったときに、ゲームが落ちるおそれがあるという警告が出た場合は、次の回を始めないでください。
- 高速モードでは画面の動きと音がとても速く続きます。

### おすすめの組み合わせ

- MeldTicket40（錬金チケットを最大 40 枚まとめて使い、鑑定BOX の受け取りも自動で行う MOD）：蒸気機関と錬金という、拠点での繰り返し作業をどちらも減らせます。

### 他の MOD との併用

- AutoSteamApp など、蒸気機関を自動で進めるほかのツールとは一緒に使わないでください。同じ回でキーを押してしまいます。

### クレジット

- SharpPluginLoader（Fexty、MIT License）：https://github.com/Fexty12573/SharpPluginLoader
- AutoSteamApp（"Automatic Steam Works"）：キー入力・動画スキップ・大当たり後の再開というアイデアの元です。コードは使っていません。
- Dear ImGui と ImGui.NET（MIT License、SharpPluginLoader に同梱）：状態表示に使っています。

### 必要なもの

- Monster Hunter: World: Iceborne（PC / Steam）ver. 15.23（build 421810）
- SharpPluginLoader 2.0.0（https://github.com/Fexty12573/SharpPluginLoader）と .NET 8 ランタイム。ほかの版では一部の機能が止まることがあります。

### 導入

- SharpPluginLoader 2.0.0 を先に導入します。
- zip をゲームフォルダ（`MonsterHunterWorld.exe` のある場所）に展開し、`nativePC\plugins\CSharp\SteamAutoPress\SteamAutoPress.dll` の位置に置かれるようにします。
- 設定ファイル `nativePC\plugins\CSharp\SteamAutoPress\SteamAutoPress.json` は初回起動時に作られます。編集はゲームを閉じてから行ってください。

### 設定メニュー（F5）

- ゲーム中に `F5` を押すと、設定メニューが開きます。この MOD に入っているので、ほかに導入するものはありません。
- メニューには、導入している SharpPluginLoader の MOD がすべて並びます。LoneWolfYamamoto の MOD は、ほとんどがゲーム中にオン/オフと設定を変えられます。
- この作者の MOD を複数入れていても、メニューは 1 つだけです。
- 初めは英語で、画面の上で日本語に切り替えられます。各 MOD の設定画面も同じ言語になります。メニューのキー（`MenuKey`）、言語、変えた値は `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json` に残ります。自分の設定画面を持つ MOD の設定は、その MOD の json に残ります。
- メニューで変えた値は、MOD の設定ファイルを書き換えても、次の起動でまた使われます。変えるときはメニューで変え直すか、ゲームを閉じて `ModMenuSettings.json` を削除してください。

### 削除

- ゲームを閉じて `nativePC\plugins\CSharp\SteamAutoPress` フォルダを削除します。
- この作者の MOD をすべて削除したら、`ModMenuSettings` フォルダも削除できます。

### 注意

- 非公式の MOD です。Capcom および Nexus Mods とは関係ありません。Monster Hunter は株式会社カプコンの商標です。
- ゲームの実行中にメモリ上の値を読み書きします。セーブデータのバックアップを取り、自己責任でお使いください。
- 無保証です。使用によって生じた損害について、作者は責任を負いません。

### ライセンス

- MIT License（Copyright (c) 2026 LoneWolfYamamoto）。ソース：https://github.com/LoneWolfYamamoto/SteamAutoPress
