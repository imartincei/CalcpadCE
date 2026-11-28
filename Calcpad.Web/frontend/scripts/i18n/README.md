# i18n pipeline

One script owns the whole pipeline. It extracts the pinned VS Code pack subsets,
imports exact matches into the locale catalogs, generates the Monaco NLS cache
at build time, and validates provenance.

The locale list is the single source of truth in
`calcpad-frontend/src/i18n/locales.json`. It records each tag, endonym, aliases,
language fallback, VS Code pack folder, and whether the locale gets a shared UI
catalog and a Monaco map. The script generates the typed
`calcpad-frontend/src/i18n/locales.generated.ts` from it.

## Usage

Run from `Calcpad.Web/frontend`, or use the `calcpad-web` package scripts:

```sh
node scripts/i18n/i18n.mjs                 # update generated files and Monaco cache
node scripts/i18n/i18n.mjs --check         # verify catalogs, provenance and Monaco overrides
node scripts/i18n/i18n.mjs --monaco-cache  # refresh only the Monaco cache
node scripts/i18n/i18n.mjs --locale=pt-BR
node scripts/i18n/i18n.mjs --verbose
node scripts/i18n/check-vscode-english.mjs # verify English at each module/key
```

```sh
npm run i18n
npm run i18n:check
```

`--locale` limits extraction, catalog import, and Monaco generation to one
locale. `--check` never writes repository files and exits non-zero when the
catalogs, provenance, or Monaco override keys are stale.
It compares the Monaco cache only when the cache exists; the maps and overrides
are build output.
`--monaco-cache` writes only the build cache under
`calcpad-web/node_modules/.cache/calcpad-monaco-nls/`; the maps and overrides
are not committed.
`check-vscode-english.mjs` verifies the English text at every
`vscode.index.json` module/key.
Monaco entries use the installed editor; shared-UI entries are fetched from the
pinned VS Code source and cached under `node_modules/.cache`.
CI runs this check; no English source file is committed.

## Layout

```
scripts/i18n/
├── i18n.mjs
├── check-vscode-english.mjs
├── README.md
└── data/
    ├── vscode.index.json        English -> ID and VS Code module/key
    └── vscode.langpack.<locale>.json
```

The registry lives in
`calcpad-frontend/src/i18n/locales.json`.
The script writes `calcpad-frontend/src/i18n/locales.generated.ts` and the
locale catalogs next to it.
It never writes `calcpad-frontend/src/i18n/messages/en.ts`.

## Message IDs

The catalogs use stable message IDs; English lives in
`calcpad-frontend/src/i18n/messages/en.ts`.
Missing IDs fall back to English.
See
[`messages/README.md`](../../calcpad-frontend/src/i18n/messages/README.md)
for the catalog, community and ID conventions.

### English source and the VS Code index

`en.ts` is the only English source.
It is edited by hand and the pipeline never generates or overwrites it.
English has `"catalog": false` in `locales.json`, so it is not part of
`CATALOG_PACKS` and has no generated catalog.

`vscode.index.json` is a lookup bridge, not a second English source.
The VS Code packs are keyed by `module::key`, so the index maps each English
text to one message ID and to the module/key locations that contain that text.
The generator uses those locations to read the pinned pack and write the
translation under the ID.
It does not copy the index text back into `en.ts`.

`vscode.index.json` is curated with the pipeline, not with individual
translations.
Normal translation work does not edit it.
Only IDs already listed there reuse a VS Code pack translation.
Adding an ID to `en.ts` does not create an index entry.
A new string without an existing entry is app-specific, even when the same
English text happens to exist in VS Code.
The contributor chooses its ID and English text in `messages/en.ts`, following
the ID convention, and adds the translation to `community/<locale>.ts`.
Extending the index is a separate pipeline change: it requires locating the
real `localize` call at the pinned tag and updating both `vscode.index.json`
and `en.ts` to the same English text.
It is not required to translate a Calcpad string.

The data flow is:

```text
messages/en.ts
vscode.index.json
vscode.langpack.<locale>.json
        |
        v
    i18n.mjs
        |
        v
messages/<locale>.ts
```

`--check` enforces that the English text of every index entry equals
`en.ts[id]`.
A mismatch is an error; the script never picks one side and overwrites the
other.
The runtime does not load the index: `src/i18n/index.ts` imports `en.ts` and
the locale catalogs, and `fallbackLocale: 'en'` resolves missing IDs.

## Rules

- `locales.json` decides which packs are processed.
  Edit it first, then run the script.
- `vscode.langpack.<locale>.json` is extracted from the pinned VS Code pack.
  It is created on first run and must not be edited by hand.
- `calcpad-frontend/src/i18n/messages/<locale>.ts` and
  `provenance.<locale>.json` are generated for every locale with
  `"catalog": true` by merging the pack with `community/<locale>.ts`; do not
  edit generated entries.
- `calcpad-frontend/src/i18n/community/<locale>.ts` is the human-editable
  community source. Its `ui` and `monaco` sections are merged into the generated
  catalogs and maps.
- `community/<locale>.provenance.json` is generated: missing origins come from
  `git blame` on the community `.ts` file.
- `zh` is `"catalog": true`; its shared UI catalog combines the VS Code pack
  with the community file.
  Its Monaco map still comes from `vscode-language-pack-zh-hans`.
- The pseudo-locale pack `vscode-language-pack-qps-ploc` is intentionally
  excluded.
- Generated catalogs are overwritten by the script; edit
  `community/<locale>.ts` instead.
- The VS Code pack is keyed by `module::key`, not by English text.
  `vscode.index.json` is the English bridge.
  Every index entry must point at a real `localize` call with the same English
  text in VS Code at the pinned tag.
- `messages/en.ts` is the hand-edited English source.
  `vscode.index.json` must match its text; a mismatch fails `--check` and is
  never resolved by rewriting either file.
- Do not edit `vscode.index.json` as part of normal translation work.
  Only IDs already in the index reuse the pack; new app strings go through
  `messages/en.ts` and `community/<locale>.ts`.
  Extending the index is a separate pipeline change.
- A word can have several translations across modules.
  Only keys with one unique translation are imported; the rest stay English
  until the community decides.
- A Calcpad-only string with no VS Code correspondence does not belong in the
  shared pack; leave it English or add a reviewed community entry.
- `vscodeSource` records `vscode-monaco` or `vscode-shared-ui`.
- Community overrides use `source: "community"` and `replaces: "vscode"`.
  The generator derives both from `community/<locale>.ts`; review happens there.

See `TRANSLATING.md` for the provenance policy.
