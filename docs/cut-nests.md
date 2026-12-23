# Cut nests are read-only

A nest whose status is Has Been Cut is a record of what ran on the machine, so the desktop
does not let it change (`NestStatuses.IsReadOnly`). Setting another status in Nest > Edit
unlocks it; nothing else does.

## What still works

Everything that only reads the nest: selecting parts (click and window), Copy, zoom and pan,
view toggles, plate navigation, Validate, Simulate Cutting, Calculate Cut Time, View in CAD,
Post, reports, part printouts, exports, Save and Save As (the status change itself must be
saved), and Nest > Edit. Copy remembers the parts without arming placement; they paste into
any editable nest. Validate opens Cutting Inspection with its mode fixed to Validate. Save and
Post skip the MaterialLedger item-code recheck: a cut nest's codes are a record of the sheets it
used, not a claim on free stock.

## What is refused

Every edit of the nest: the Edit menu's Cut, Paste, Paste in Place, Undo and Redo; the Nest
and Plate menus' edit commands (Nest > Machine lists the machine but cannot change it); the
toolbar's Auto Nest, Sheet Cut-Off, Trim/Extend Cut-Off, Plan Cutting and Sequence by Path; dragging,
nudging, pushing, rotating or deleting parts; the plate view's right-click menus, cut-off
drags and grain indicator; dropping drawings on the plate; and the side panel's drawing and
plate commands (import, libraries, Update Drawings, edit in the converter, drawing properties, delete, clean,
save to the library, remove, duplicate, move and sort plates, Edit Plate). Opening a server
job's result refuses before it is kept on the server, so the job stays open for a later review.
The window title ends in `(Read-Only)`.

In the Edit Nest dialog (**Nest > Edit**), the status stays editable, and so does the name in
Database mode. Changing the status away from Has Been Cut is
applied before the dialog's other fields, so edits made in the same dialog are kept; on a nest
that stays cut, those other edits are refused and the view keeps its cut-off settings.

## Enforcement

Two layers, so an edit a missed command makes is not kept (best effort for edits outside a
scope, which are found by fingerprint):

1. **Commands.** `MainForm.ReadOnlyEnableCheck` and the commands' own enable checks disable
   them while the active nest is read-only; `EditNestForm.UpdateReadOnly` disables the side
   panel buttons and returns the view to selection; `PlateView.IsReadOnly` keeps selection but
   drops editing input; side panel commands call `EditNestForm.RefuseIfReadOnly` first.
2. **Recording.** `NestUndoRecorder` (shared with Avalonia) opens a refused `ChangeScope` on a
   read-only nest: whatever the scope changed is rolled back to the last recorded state when it
   is disposed, completed or not, and `EditRefused` is raised (WinForms explains it in a message
   box). A scope that changed nothing refuses nothing. An edit made outside any scope, found by
   fingerprint before the next scope, Undo, Redo or save, is rolled back the same way instead
   of being committed as "Change". Undo and Redo do nothing while the nest is read-only: a
   restore carries the status over, so it would edit the cut nest.

New edit commands need no extra code for the second layer, since every edit goes through
`BeginChange` (see [undo and redo](undo-redo.md)), but should be disabled with the others so
the user is not offered an edit that is then rolled back.

Not covered: the Avalonia desktop gets only the second layer. It rolls refused edits back
without saying why (an Auto Nest still reports its result). Its Edit Nest dialog has a
**Status** box, and setting another status there unlocks a cut nest, but unlike WinForms it
does not apply that change first: the dialog's other edits made at the same time are rolled
back without a word, so set the status, click Done, then edit again. The nest server
does not check the status.

## MCP tools

The MCP tools check it themselves:

- Every tool that changes the session's nest refuses one that Has Been Cut (`SessionEdits.ReadOnlyRefusal`)
  and changes nothing. Loading or making another nest replaces it as usual, and the tools that only
  read, post, export or print it still work.
- `save_server_nest` refuses to save over a nest that Has Been Cut on the server. `asNew` still copies
  it, and the copy starts as Draft, since a cut one could not be saved again; the ledger codes of the
  sheets the original used are then conflicts to remove or keep (see
  [save_server_nest](mcp-nest-server-tools.md#save_server_nest)).
- `renest_server_nest` accepts only Draft and Quote nests, and `make_nests` merges only into Drafts.
- `update_server_nest` changes a cut nest's saved fields, its status included, which is how an agent
  unlocks one: set another status, then `load_nest` it again. `update_server_nest_drawings` updates a
  nest of any status, and its result notes one that is not Draft or Quote.
