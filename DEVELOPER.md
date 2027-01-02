# Developer Documentation for CalcpadCE

## Adding a New Example `.cpd` to the Documentation

Put new `.cpd` examples in a suitable directory under `Examples/`.
If you want to add a new category, add a directory under `Examples/Engineering/` or `Examples/Structural/` with an `_intro.md` file, explaining what the new category is about.

You must generate an HTML stub of the example used for automatic testing in continuous integration by running `python .github\scripts\compare_renderings.py --write`.
See [Automatic Rendered Output Validation](#ci-automatic-rendered-output-validation).
If the example produces random output (which should be avoided), add it to the denylist in `.github\scripts\compare_renderings.py`.
Then, it won't be used for quality assurance.

Add an entry to `docs/examples.yml` to let the example show up in the documentation.
The entry's name must match the `.cpd` filename without the extension.
The name will also be used as the title of the example.

Describe in a few words what the example does, and add this text as an HTML comment to the first line of the `.cpd` file.
The text will be displayed above the example and the HTML comment will be stripped prior to rendering.
Latex is possible by enclosing it with `$...$`.
Please note the `'` at the beginning:

`'<!-- ... -->`

The output is automatically rendered and displayed side-by-side with the CalcpadCE code.
See [Building the Documentation](#building-the-documentation) how to generate a preview locally.

## CI: Automatic Rendered Output Validation

When filing a PR, the GitHub Actions check if any code change leads to a change in the rendered CalcpadCE output.
This is done by rendering the CalcpadCE example and test worksheets under `Examples/` and `Test/` and comparing them to the HTML stubs, saved as siblings alongside the `.cpd` files.

The CI build will fail if a difference is detected and the HTML stub isn't updated accordingly.
Then, a unified diff is printed in the CI log showing the change in question.

If the change is intentional, the HTML stub needs to be regenerated to reflect the updated output.
Run this script with the `--write` argument.
It will regenerate all stubs which need an update.

```bash
pip install beautifulsoup4
python .github\scripts\compare_renderings.py --write
```

Now, when filing the PR, the diff will not only show the code changes but also any resulting changes to the rendered output.

### Run the CI Check Locally

Before filing the PR, you can run the script locally without regenerating anything to check if there are any unexpected changes to the rendered output.
Any change will be printed to the console.

```bash
python .github\scripts\compare_renderings.py
```

### Implementation Details

The HTML stubs are prettified before being stored and compared to generate human-readable diffs.
This also prevents false alarms if only whitespace changes occur, or for example if just the order of HTML attributes change.
Furthermore, any decimals in the rendered output are compared with tolerance, because the last digits of floating-point numbers vary when running on different platforms (AVX2 CPU extensions of different architectures/CPU manufacturers behave slightly different at the edge of precision).

Also, any values are only re-written if they exceed the tolerance to not clutter the PR diff with changes in the last digits of some decimals.
If you want to override this behavior (for whatever reason) and overwrite all decimals, run the script with `--write --force`.

## Building the Documentation

.NET SDK 10, Python and NPM need to be installed.

Install the following Python/NPM dependencies and build the CLI:

```pwsh
pip install mkdocs
npm install --no-save --package-lock=false --prefix . mathjax@4 @mathjax/mathjax-newcm-font@4
cp -r node_modules/mathjax/* docs/javascripts/mathjax/
md -f docs/javascripts/mathjax/output/fonts/mathjax-newcm
cp -r node_modules/@mathjax/mathjax-newcm-font/* docs/javascripts/mathjax/output/fonts/mathjax-newcm/
dotnet build Calcpad.Web/frontend/calcpad-cli
```

The example `.cpd` files are rendered via a hook when the documentation is built.
The hook calls CalcpadCE CLI for each example and spits out an HTML stub (without headers/body).

Generation can be started by invoking this command.
A local webserver will spawn to serve the rendered documentation:

`mkdocs serve`

## Branches

| Branch | Purpose | Docs |
| --- | --- | --- |
| `main` | The next version, released as betas and then as `vX.Y.0` | [`/beta/`](https://imartincei.github.io/CalcpadCE/beta/), updated by beta tags |
| `release/X.Y` | Fixes for the stable `X.Y` version, released as `vX.Y.Z`. Only created when a fix is needed | [Site root](https://imartincei.github.io/CalcpadCE/), updated by stable tags |
| `feat/*`, `fix/*`, `docs/*`, etc. | Short-lived work, merged by PR | PR preview |

- All PRs are squash merged, so each PR is one commit.
- Only merge a feature into `main` when it is ready for the next beta.
- Never merge a release branch into `main`, or `main` into a release branch.
- Document beta features in the normal docs pages on `main`.
- Docs are deployed when a tag is pushed, so they always match a released version. Only the latest stable and beta releases are deployed.

### Patching a Stable Release

Items marked with 🫵, require an action by you.

- 🫵 If `release/X.Y` does not exist yet, create it from the latest `vX.Y.Z` tag:

```sh
git fetch origin --tags
git push origin 'v8.0.0^{commit}:refs/heads/release/8.0'
```

- 🫵 Merge the fix into `main` first.
- 🫵 Cherry-pick the squashed commit to a branch from the release branch, and open a PR into the release branch:

```sh
git fetch origin
git switch -c fix/my-fix-8.0 --no-track origin/release/8.0
git cherry-pick -x <commit>
```

- 🫵 In the first PR after a release, set the version in `Directory.Build.props` to the next patch with the `-preview` suffix.
- If the bug does not exist on `main`, or the code has changed too much to cherry-pick, fix it directly in a PR to the release branch.
- 🫵 When the patch is ready, follow [Stable Release](#stable-release).

Corrections to the stable docs work the same way, and are published with the next patch release.

## Application versions

Release builds take their version from the tag, without the leading `v`.
They ignore `Directory.Build.props`.

Local desktop, web, extension UI, and server builds use the version in `Directory.Build.props`.
PR, main, and release branch CI builds use it too, and append the short Git revision.
Keep the `-preview` suffix when bumping the version to distinguish development builds from published releases.
The VS Code plugin uses a development placeholder when building locally.
Release packaging uses the resolved version.

## Creating a Release

Releasing is automated via GitHub Actions.
The tag you push decides which workflow runs:

| Tag | Workflow | Result |
| --- | --- | --- |
| `vX.Y.Z` | `stable-release-build.yml` | Stable release, marked "Latest" |
| `vX.Y.Z-<suffix>` | `beta-release-build.yml` | Beta release, **not** marked "Latest" |

Both build the same artifacts.

### Stable Release

Tag `vX.Y.0` on `main`, and patches (`vX.Y.1` and later) on `release/X.Y`.

- 🫵 Push a tag in the format `vX.Y.Z`.
- The artifacts for all platforms are built.
- A release draft is created on the repo's Releases page.
- A workflow is triggered to create a PR updating the version on the website.
- The stable docs are deployed to the site root.
- 🫵 Edit the draft and the automatically generated release notes. Remove all release notes lines:
  - starting with `chore:`, `CI:`, `docs:`
  - refactorings, which are not relevant from the user's perspective
  - fixes which addressed only unreleased code
- 🫵 Click on "Publish Release".
- The `Publish to WinGet` workflow is triggered to create a PR in [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs/pulls?q=is%3Apr+calcpadce) with the Windows setup installer. If it fails, rerun it manually with the release tag.
- 🫵 Write an announcement on GitHub Discussions.
- 🫵 After releasing `vX.Y.0`, bump the version in `Directory.Build.props` on `main` to the next minor beta release with the `-preview` suffix like `X.Y.0-beta1-preview`.
  The previous release branch, if any, is then retired.

### Beta Release

See Stable Release with the following exceptions:

- GitHub releases keeps the latest stable release marked "Latest".
- Release notes can be omitted.
- No website bump and no WinGet submission.
- Docs are deployed to `/beta` instead of `/`.
- 🫵 Bump the version in `Directory.Build.props` on `main` to the next beta release with the `-preview` suffix.
