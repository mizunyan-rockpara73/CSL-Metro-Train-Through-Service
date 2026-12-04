# Metro Train Through Service

A **Cities: Skylines** mod that enables one-way through-service operations from surface Train tracks to Metro networks, allowing trains to run seamlessly onto metro tracks.

* **Latest Version:** v1.0.3.0
* **Steam Workshop:** [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3842887384)
* **Blog / Guide:** [asobu.blog](https://asobu.blog/blog/metro-train-through-service-en/)
* **Author:** Mizunyan  (Steam Workshop Name：rockpara73)

---

## Requirements

* **Harmony 2.2+** (Requires the [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2040656402) mod subscribed and enabled in-game)

## Features

* **Train-to-Metro Through-Service:** Allows surface Train lines to connect into and run directly through Metro tracks.
* **Track Connection & Pathfinding Patches:** Uses Harmony patches to adjust track connection rules and vehicle pathfinding behavior at transition nodes.

## How to Use

1. Subscribe to and enable **Harmony** and **Metro Train Through Service** in the Content Manager.
2. Load your city in-game.
3. Connect surface Train tracks to Metro tracks and set up your transit lines across the connected networks.

## Building from Source

1. Open the `.csproj` file in Visual Studio.
2. Restore NuGet packages (such as `CitiesHarmony.API`) or add references to `0Harmony.dll` / `CitiesHarmony.API.dll`.
3. Add references to the required DLLs from your Cities: Skylines installation folder (`Cities_Data/Managed/`):
   * `Assembly-CSharp.dll`
   * `ColossalManaged.dll`
   * `ICities.dll`
   * `UnityEngine.dll`
4. Build the solution (`Release` / `Any CPU`) to generate `MetroTrainThroughService.dll`.

## License

This project is licensed under the MIT License. See the `LICENSE` file for details.

---

# Metro Train Through Service（日本語）

**Cities: Skylines** において、地上鉄道（Train）から地下鉄（Metro）への直通運転を可能にするMODです。

* **最新バージョン:** v1.0.3.0
* **Steamワークショップ:** [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3842887384)
* **解説ブログ:** [asobu.blog](https://asobu.blog/blog/metro-train-through-service/)
* **制作:** みずにゃん (Steam Workshop Name：rockpara73)

## 前提MOD

* **Harmony 2.2以上**（Steamワークショップの [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2040656402) をサブスクライブして有効化してください）

## 主な機能

* **鉄道→地下鉄の直通運転対応:** 地上鉄道（Train）の路線を地下鉄（Metro）の線路へ乗り入れさせ、系統をまたいだ直通運転を実現します。
* **接続ルール・経路探索の調整:** Harmonyパッチにより、接続ノードでの線路接続判定や車両の経路探索・運行挙動を直通運転に対応させます。

## 使い方

1. コンテンツマネージャーで **Harmony** と **Metro Train Through Service** の両方を有効にします。
2. セーブデータを読み込みます。
3. 地上鉄道と地下鉄の線路を接続し、直通させたい路線（ライン）を設定します。

## ビルド方法

1. Visual Studio で `.csproj` ファイルを開きます。
2. NuGetパッケージ（`CitiesHarmony.API`）を復元するか、`0Harmony.dll` / `CitiesHarmony.API.dll` への参照を追加します。
3. Cities: Skylines インストール先（`Cities_Data/Managed/`）にある以下のDLLを参照に追加します。
   * `Assembly-CSharp.dll`
   * `ColossalManaged.dll`
   * `ICities.dll`
   * `UnityEngine.dll`
4. ビルドを実行すると `MetroTrainThroughService.dll` が生成されます。

## ライセンス

MIT License のもとで公開しています。詳細は `LICENSE` ファイルをご確認ください。
