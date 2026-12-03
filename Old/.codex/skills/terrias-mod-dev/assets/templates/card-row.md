# Card Row Template

- Data file: `src/resource/Terrias/data/Card/terrias.csv`
- Text file: `src/resource/Terrias/text/Card/terrias.csv`
- Runtime full id: `Terrias_terrias_<Id>`
- Pack: one of the full `Terrias_terrias_cardpack_*` ids.

Checklist:

- `InitScript` / `UseScript` call `CS.Terrias.Dll.Scripting.CardScripts.*`.
- `InitScript` sets `BaseScript`.
- Target cards use `AttackCardItem` and `Action=Attack`.
- Description placeholders match `AddDescription`.
- Display setup and runtime behavior are kept in sync through C#.
- Image path exists under `src/resource/Terrias/assets`.
