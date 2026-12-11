# Compact card labels (amends the label look of 2026-12-10-augment-advisor-design.md)

## Why

The user saw the labels in a live game and found them too big for what they say ("整体size 太大 信息就这么多")
and asked why the games count shows. From four compact designs (`artifacts/compact-options.png`) they chose
**3, the tab on the card's top edge** ("用 3 卡顶标签").

## What changes

Reference pixels at 1920x1080, mapped to the client like the old pill (`ScreenMap`). Card centre `c`, card top 194.

- **Tier tab** `(c-27, 156, 54, 34)`, radius 8, filled with the tier colour (S gold, A teal, B light grey, C red as
  today), the letter in Ink, 26 px bold, centred.
- **Recommended:** a 3 px gold border on that tab, and `★ <label.recommended>` (16 px bold, gold) centred above it in
  `(c-50, 130, 100, 24)`. The old gold "推荐" tag box is gone.
- **Synergy line:** a dark pill (Ink, alpha 220, radius 10) right of the tab, from x `c+33`, y 162, height 22, as wide
  as its text plus 12 px, at most 300 px; the text (16 px bold) in the line colour (teal for 强联动/联动/搭配, red for
  冲突), the same words as today (`line.*`). Too long: shrink to 13 px, then ellipsize.
- **Games count:** never shown (`LabelTexts.Games` goes). The score already shrinks small samples (n/(n+200)).
- **Few games (<30) and New:** the tab turns grey and holds the word (`label.fewGames`, `label.new`, 16 px bold),
  as wide as the word plus 16 px, at least 54 px, centred on `c`.
- **Held list unknown:** shown nowhere ("就算显示'未知已选' 不用显示了 以后", user, 2026-12-10): `label.heldUnknown`
  and the tray line `tray.heldUnknown` are removed; only the log records it. The synergy line then follows the
  existing rule for an unknown held list.

Everything else (when labels show, which line is chosen, thresholds, fonts per language, click-through,
capture exclusion) is unchanged.

## Claude's calls

The grey word tab for few games / new, the exact pixel sizes (taken from the
mockup), and keeping 强联动 as its own word.

## Checks

- Layout test: for layouts 3 and 4 at 1920x1080, 2560x1440, 3440x1440 and 1280x720, every tab, star and line area
  lies inside the client, intersects no card, name strip or reroll band, and no two labels' areas intersect.
- Builder tests: no games text; no 未知已选 on a label when the held list is unknown; word badges for few games / new.
- Preview `artifacts/label-preview-1440.png` (screen 2 of the worked example at 2560x1440) matches row 3 of
  `artifacts/compact-options.png`.
