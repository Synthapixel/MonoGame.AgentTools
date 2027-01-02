# contact-sheets
Reviewing motion with contact sheets: choosing a time range, frame count and crop, comparing before and after, and GIFs for the user.

A contact sheet lays frames side by side in one image so timing, spacing and arcs can be judged at a
glance, as animation and VFX reviews do. Each tile is labeled with its frame number and game time.

capture returns one: 12 frames across the run by default, or what its `sheet` option asks for. When
you already know the moment to check, pass it there and save a call. contact_sheet makes another sheet
from a capture's saved frames without re-running, for zooming in after seeing the first one. Both
pick `count` saved frames evenly between `from` and `to` (game seconds). Use a short range around the moment of interest (an impact, a launch) with 8 to 16 frames
rather than the whole capture. When the frames worth seeing are known, such as just before and after an
input, list them: `frames: "5,45,60,100"`, instead of `from`, `to` and `count`. Each must have been saved. `crop` ('x,y,width,height' in frame pixels) zooms into an effect; crops
smaller than a tile are enlarged by a whole factor so pixels stay crisp.

## Before and after

To check a change, capture before it, make the change, and capture again with `sheet: { baseline:
"<the first capture's folder name>" }`, from its result; contact_sheet takes `baseline` too. Neither needs a `name`: a
baseline you keep comparing with isn't pruned. Every frame saved in both is compared
(within `from`, `to` and `crop`), and the result starts with the verdict:

- `212 frames compared, all identical`: nothing changed, so there's no image.
- `212 frames compared, 3 differ: f63-f65 (worst f64, 2.10%)`: which frames differ, and the one with the most pixels changed.
- `200 of 212 frames compared, those 200 identical; not compared: 12 saved only in A (f201-f212)`: one run
  ended early or saved fewer frames, so this isn't a clean result.

The image shows the frames that differ most, in time order: 6 by default, at most 12 (`count`), or the ones listed in `frames`, shown even if identical. Each row is the
same frame from both (A is the baseline, B the new capture) and a third tile with every changed pixel in
red, brighter for larger changes, plus the percentage changed. The same build and arguments draw the same
frames, so any red is a real difference: a faint opacity change still shows. `diff: false` drops the third
tile for larger A and B, to judge by eye, and shows evenly spaced frames even when all are identical. The HUD
(captured with `hud: true`) is left out of the comparison and shows in blue; anything else the game draws from wall-clock time or memory (its own FPS counter, say) differs in
every frame, so crop it out. Both captures need the same fps and size. Compare numbers by reading both summary.json files.

To compare two frames of one run, pass pairs in `frames`: `"15:75,50:55"` compares f15 with f75, and f50 with
f55, each a row as above. Use it to check that a reset gives the picture it started with, or that something has
stopped moving. The result starts with `2 pairs compared, 1 differs: f50:f55 (0.03%)`. With a baseline, `15:75`
is its f15 and this capture's f75, for an event that moved, and a plain number is the same frame from both;
the first line still covers every frame by number, and each pair's result is listed with the rows.

Only saved frames can be used: capture with save `all` (default) or `every:N` first. Sheets are saved in
the capture's `sheets/` folder and stay at most 1568 px wide, the size model clients keep without
downscaling.

## GIFs for the user

You can't watch an animation, but the user can. When they should judge motion (timing, feel, an A/B
choice between two versions), make a GIF with the gif tool and give them its path: it plays on a
double-click in Windows, in browsers and in chat apps. It takes the same `from`, `to`, `crop` and
`baseline` as contact_sheet (baseline plays A beside B; `diff: true` adds the changed pixels as a third
panel, off by default since people judge motion best from A and B; turn it on when the comparison
sheet shows a small fraction changed but not none, since A and B then look alike in motion), plus `fps` (frames of game time per second, at
most 50; 30 by default, and one that divides the capture's fps keeps spacing even), `speed` (below 1 is
slow motion, useful for fast effects) and `width` per frame (640 by default). GIFs are saved in the
capture's `gifs/` folder. Their 256 colors are dithered with a fixed pattern, so smooth gradients look
slightly grainy: judge fine color in the PNG frames or contact sheets.
