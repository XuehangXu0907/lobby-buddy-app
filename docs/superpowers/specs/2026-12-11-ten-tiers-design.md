# Ten tiers, ranked per champion

## Why

The in-game label shows one of four tiers, S, A, B or C, from a card's score (the augment's win rate on this champion
minus the champion's average, shrunk by sample size, plus the synergy with held augments; fixed lines S >= 3, A >= 1,
B > -2, C <= -2 points). The user found this too coarse, "特别是c": on the full patch 16.23, C holds 39% of all
(champion, augment) rows and runs from -2 to -25 points, so a slightly weak card and a terrible one look the same. They
asked for at least eight tiers, "比如 sss ss s a b c d z zz zzz".

## Goals

- Ten tiers: SSS, SS, S, A, B, C, D, Z, ZZ, ZZZ.
- Tiers rank a card among the augments of the player's champion (the user's choice, "每个英雄排名").

## Non-goals and anti-goals

- No win rates, ranks or percentages on the labels (Riot's policy, and the user's earlier decision).
- Card reading, the synergy line, the recommended star and the few-games and new badges do not change.
- The scoring formula itself does not change; only how a score becomes a letter.

## Approaches

1. **Fixed score lines** (SSS >= 6, SS >= 4, S >= 2.5, A >= 1, B >= -0.5, C >= -2, D >= -3.5, Z >= -5.5, ZZ >= -8,
   ZZZ below), fitted to 16.23. Each letter means the same everywhere and synergy points add on directly; but a
   champion whose augments are all alike gets mostly B and C, and a young patch drifts to the middle.
2. **Ranking per champion** (chosen). Every champion uses the whole scale, the same in every patch. The cost: a letter
   only says where the card stands for this champion, so small differences can look large on a champion whose augments
   are all alike, and synergy has to be placed against the ranking (below).

## Design

- **Ranked set:** the champion's augments with 30 or more games in the statistics version the game uses (unchanged
  version choice), each with its single-card score (shrunk delta, as today). Checked 2026-12-11: every champion has at
  least 105 such augments in 16.23 and 68 in 16.24.
- **Shares from the top:** SSS 3%, SS 5%, S 7%, A 15%, B 20%, C 20%, D 15%, Z 7%, ZZ 5%, ZZZ 3% (cumulative 3, 8, 15,
  30, 50, 70, 85, 92, 97, 100).
- **Lines from the ranking:** each tier's lower line is the single-card score at that share of the ranked set. A card's
  tier compares its full score (single plus synergy, as today) with those lines, so a strong combination can lift a
  card above its own rank and a conflict can drop it. (Claude's call: the ranking stays the champion's, synergy keeps
  its effect.)
- **Ties:** equal scores get the same, higher tier.
- **Rarity:** silver, gold and prismatic augments are ranked together, as one list per champion. (Claude's call: the
  user asked for a ranking per champion; one screen shows one rarity, so the order on a screen is the same either way.)
- **Computed once** per champion and statistics version, when the statistics load, not per frame.
- **Labels:** the letters replace S/A/B/C in the tier tab, which already widens for longer text. Colours run from gold
  (SSS, SS, S) through green (A) and grey (B) to orange (C, D) and red to deep red (Z, ZZ, ZZZ); exact values are the
  builder's, readable on the dark card like today's.
- **README** (English and Chinese): the tier description changes to the ten letters and the ranking. The README
  pictures still show the old letters; they stay until new screenshots are taken.

## Left to the builder

Code structure, the exact colours and letter size, and how a set too small to rank (not seen in today's data) is
handled, as long as it never shows a tier from fewer than 20 ranked augments.
