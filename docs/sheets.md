# ARTO Sheets

Sheet sets for the drawings of ARTO Draft. Open a **project folder** (or type `SHEETS` in ARTO Draft): it holds the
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
wide), a strip along its foot (20 to 100 mm high, with the ruled table at its right end) or free boxes, dragged and
resized on the preview or set in millimetres from the frame's right and foot. Choose its rows:
the firm's logo and details, the client and project, the drawing's particulars, a revision
table, the north point or your own words. Each row has a label, lettering size and bold, and stands either at the top or
in the ruled table. The sheet is shown beside as it will look.

A saved template goes into your library, so it is offered in every project, and into the project that uses it, so its
sheets look the same on another computer. Pick one per sheet under **Title block**; **Usual** is the built-in layout.

## The window

A menu bar holds every command. Each sheet opened from the tree has a tab (Ctrl+W closes it), and the designer has one
too. The buttons at the ends of the menu row, or Ctrl+B and Ctrl+Alt+B, fold away the drawing tree and the properties.
The command bar at the foot (Ctrl+K) runs any menu command, opens a sheet or places a view by typing part of its name.
