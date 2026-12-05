<a id="lua-scripts-for-davinci-resolve-free-edition"></a>

# DaVinci Resolve（免費版）的 Lua 腳本 / Lua scripts for DaVinci Resolve (Free edition)

Resolve 免費版無法從 app 外部操控，但可以透過 **Workspace → Scripts** 在內部執行 Lua 腳本。請把這七個腳本複製到：

```
%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility
```

它們就會以檔名出現在那個選單中。

這些腳本隨 [DeskBridge](../README.md) 一起提供，給你的 Muse 使用。檔名仍以 `Muse - …` 開頭，所以你之前以舊專案名稱安裝的副本可以繼續使用。

**執行方式：** 在 Resolve 中開啟專案，開啟 **Workspace → Console**（這樣才看得到每個腳本印出的報告），然後選 **Workspace → Scripts → "Muse - …"**。

| 腳本 | 功能 | 要先修改的地方 |
| --- | --- | --- |
| Muse - 1 Project Setup | 在目前的專案中建立標準素材夾（A-Roll、B-Roll、Audio、Graphics……）。可以安全地重複執行。 | 如果專案不同，修改 BINS 清單 |
| Muse - 2 Import Footage Folder | 把資料夾（含子資料夾）裡的每個媒體檔匯入一個素材夾 | FOLDER、TARGET_BIN |
| Muse - 3 Rough Cut From List | 建立時間軸，依清單順序把指定的片段首尾相接排好 | 片段名稱，以及選填的入點／出點秒數 |
| Muse - 4 Section Markers | 在目前的時間軸加上有名稱／顏色的標記 | 標記名稱和時間 |
| Muse - 5 Apply LUT | 對目前時間軸上的片段套用 .cube LUT | LUT_PATH |
| Muse - 6 Copy Hero Grade | 把你手動調色的主片段（hero clip）的調色，複製到同一個素材夾的其他片段 | HERO_CLIP 名稱 |
| Muse - 7 Project Report | 把素材夾／片段／時間軸／標記寫到 `Documents\Muse Resolve Report.txt`，讓你的 Muse 可以讀回來 | — |

這些腳本遵守的規則：

- 它們依照**你**指定的順序，排**你**指定的片段。它們從不自己挑選鏡次。
- 在所有版本都適用的腳本限制（無法從頭調色、無法修剪或移動已在時間軸上的片段、無法做變速，改用主片段調色複製），記載在 [BRIDGE.md — Known limits](../BRIDGE.md#known-limits)。
- 每個腳本都會印出摘要，並在有變更時儲存專案。

提示：每次工作時，你的 Muse 可以修改腳本開頭的清單（素材資料夾、片段順序、標記時間），你只要從選單執行就好。

Resolve Free can't be driven from outside the app, but it runs Lua scripts from inside via **Workspace → Scripts**. Copy these seven scripts into:

```
%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility
```

and they appear in that menu by name.

These scripts ship with [DeskBridge](../README.md) for your Muse to use. The file names still start with `Muse - …` so a copy you already installed under the earlier project name keeps working.

**To run one:** open the project in Resolve, open **Workspace → Console** (so you can see the report each script prints), then **Workspace → Scripts → "Muse - …"**.

| Script | What it does | What to edit first |
| --- | --- | --- |
| Muse - 1 Project Setup | Creates standard bins (A-Roll, B-Roll, Audio, Graphics, …) in the current project. Safe to re-run. | The BINS list, if a project differs |
| Muse - 2 Import Footage Folder | Imports every media file from a folder (incl. subfolders) into a bin | FOLDER, TARGET_BIN |
| Muse - 3 Rough Cut From List | Builds a timeline laying the named clips end-to-end in list order | Clip names + optional in/out seconds |
| Muse - 4 Section Markers | Adds named/colored markers to the current timeline | Marker names and times |
| Muse - 5 Apply LUT | Applies a .cube LUT to clips on the current timeline | LUT_PATH |
| Muse - 6 Copy Hero Grade | Copies your hand-graded hero clip's grade to the other clips from the same bin | HERO_CLIP name |
| Muse - 7 Project Report | Writes bins/clips/timelines/markers to `Documents\Muse Resolve Report.txt` so your Muse can read it back | — |

Rules the scripts follow:

- They lay the clips **you** name in the order **you** name. They never pick takes.
- Scripting limits that apply on any edition (no grades from scratch, no trimming or moving clips already on a timeline, no speed ramps, hero-grade copy instead) are documented in [BRIDGE.md — Known limits](../BRIDGE.md#known-limits).
- Every script prints a summary and saves the project when it changes something.

Tip: your Muse can edit the list at the top of a script for each job (footage folder, clip order, marker times) — you just run it from the menu.
