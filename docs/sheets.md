# ARTO Sheets

Sheet sets for the drawings of ARTO Draft. With ARTO Launcher installed, projects are chosen there: opened by itself, Sheets starts the launcher, and File >
Projects does the same.

Open a **project folder** (or type `SHEETS` in ARTO Draft): it holds the
DXF drawings and the `.artodb` database that the three ARTO apps share.

- **Drawing tree:** sheets by group, each with its issued revisions. A revision opens its PDF.
- **A sheet** has a paper size, landscape or portrait, a name plate, and any of: a drawing at a scale (one level or discipline, with or
  without room colours), a schedule of a drawing, and the project's specification table. Drag to move, drag the
  corner to size.
- **Drag onto the sheet:** the list under the tree holds every floor plan, electrical and plumbing layout, section and
  elevation of the folder's drawings, then their notes. Drag one on, double-click it, press Enter, or use Add drawing
  or Add note. A view comes in at the largest usual scale that fits the paper. Sections and elevations drawn beside a
  plan are listed by themselves and left out of that plan.
- **Name plate:** firm, client, project and north come from the project and its drawings; number, title, stage,
  revision and the people from the sheet. The firm's logo is the one chosen in ARTO Draft.
- **Looking closer:** the mouse wheel or Ctrl +, Ctrl - and Ctrl 0 zoom; drag bare paper to move about.
- **Editing:** Ctrl+X, C, V, D and Delete work on the chosen item (paste onto any sheet), arrows move it 1 mm (Shift
  10 mm), Ctrl+Z and Ctrl+Y undo and redo, and the right-click menu also brings it to the front or sends it back.
  Undo starts afresh after an issue or a change made elsewhere. Duplicate sheet copies a sheet without its revisions.
- **Make sheet set:** adds a sheet for each floor plan, electrical and plumbing layout, section and elevation in the
  folder's drawings, and a schedules sheet. Sheets already there are not made again.
- **Issue PDF set:** writes a PDF of each chosen sheet and one of the set into
  `Issues\<revision> <date>` inside the project folder, and records the revision. Issued files are never overwritten.

To send drawings with a logged transmittal, use Transmittals in ARTO.

## Title blocks

**Design title blocks** opens the designer in a tab. A block is a strip down the right of the sheet (40 to 150 mm
wide), a strip along its foot (20 to 100 mm high, with the ruled table at its right end) or free boxes. Its rows are the
firm's logo and details, the client and project, the drawing's particulars, a revision table, the north point or your
own words. Rectangles, rounded rectangles, ellipses, triangles and lines can be added, each with a fill, line colour and
line weight.

The canvas shows the block alone between two millimetre rulers, counted from the frame's lower right corner.

- Drag an item from the list onto the block. Dragging a row of a strip turns its rows into free boxes.
- Click chooses; Ctrl or Shift+click adds or removes; a box drawn over empty canvas chooses what it touches.
- A pane on the left holds the template, the items to add and the chosen item\'s settings; one on the right holds the
  commands. Both open under the pointer.
- **Arrange**, also on the right button, brings to front, sends to back, aligns, distributes, duplicates (Ctrl+D) and
  deletes (Del). **Align to** chooses the selection, the item chosen first or the block; one item alone is aligned to
  the block.
- The arrow keys move the selection 1 mm, or 10 mm with Shift. Ctrl held while dragging keeps to one direction, and Esc
  gives up a drag or chooses nothing.
- Ctrl+Z and Ctrl+Y, also under **Edit**, undo and redo.
- Pull a reference line from a ruler and drag it back to remove it. Items snap to the lines, the frame and each other.
- The wheel zooms, the middle button pans and **Fit view** shows the whole block.

A saved template goes into your library, so it is offered in every project, and into the project that uses it, so its
sheets look the same on another computer. Pick one per sheet under **Title block**; **Usual** is the built-in layout.

## The window

A menu bar holds every command. Each sheet opened from the tree has a tab (Ctrl+W closes it), and the designer has one
too. The drawing tree and the sheet's properties are panes over the canvas that open under the pointer.
