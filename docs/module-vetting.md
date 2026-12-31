# Vetting Modules

A module is a shared worksheet that other calculations include, such as a beam check in a firm-wide library.
A mistake in one reaches every calculation that uses it, so the [S3 server](s3-server.md) only gives out a module version after it was tested, vetted, and approved.

This page explains the steps, and how to test a version.
See [S3 Server → File types](s3-server.md#file-types) for how modules differ from other files.

## The steps

| Step | Who | What happens |
| ---- | --- | ------------ |
| **1. Submit** | A Contributor | Uploads the version. Only people who enter its **ID** can use it |
| **2. Testing** | Any user with access to the bucket | Tests the version, and approves it or requests changes |
| **3. Vetting** | A user with QA rights, other than the one who submitted it | Checks the calculation and the tests, and approves it or requests changes |
| **4. Approval** | An admin of the bucket | Makes it the latest version. From now on, everyone gets it |

Testing and vetting each have a status:

| Status | Meaning |
| ------ | ------- |
| **Pending review** | Nobody has given a result yet |
| **Approved** | At least one person approved it, and nobody requests changes |
| **Changes requested** | At least one person requests changes, and says in the note what has to change |

Vetting can only start once testing is **Approved**, and an admin can only approve the version once both are.

A version can't be edited, so requested changes are made in a new version, which starts again with testing.
This also applies to changes that were requested in vetting.
If the testing of a version stops being approved, for example because someone finds a mistake later, approvals of its vetting are removed.

The server does not check how a version was tested, so say it in the note.

### Submitting a version

For a new module:

1. Upload the images and data files it uses to the same bucket. In the module, write their full path, such as `{s3:my-lib}/steel/logo.png`, because a relative path is looked up beside the worksheet that includes the module. Only include modules that are already approved, for which a relative path works.
2. Open the module, and go to **Upload active file** in the **S3** tab.
3. Select a **Bucket**, check the **Key**, select **Submit as a module version for approval**, and click **Upload**.

For a new version of an existing module, or to turn a file that is already in the bucket into a module:

1. Click **Save a copy** next to the file under **Files**, and save it to a folder on your computer. The copy keeps its ID, which tells the server what your version is based on.
2. Make your changes in the copy.
3. Submit it as above, with the **Key** of the existing file.

The new version keeps the **Base ID** of the module, and gets a new **ID**.
If another version is approved before yours, yours is marked as outdated and can't be approved.
Copy the latest version, make your changes in it, and submit it again.

### Testing, vetting, and approving

Select the bucket under **Files** in the **S3** tab.
Versions that were submitted are listed under **Waiting for approval**, with their statuses and notes.
Write your **Note** first, and then click a button:

- **Approve testing** and **Approve vetting** approve that step.
- **Request changes** asks the author for a new version, and needs a note.
- **Approve for everyone** makes it the latest version, and archives the one before it. Only admins see it.
- **Reject** ends the review. An admin can reject any version, and you can reject your own.

You can change your result by clicking the other button, or take it back with **Remove my testing result** or **Remove my vetting result**.
If you requested changes, the status stays **Changes requested** until you do, even if others approve.

Two more buttons help you to test:

- **#include** inserts a reference to this exact version, to use it in a test worksheet.
- **Save a copy** saves it to your computer, to read it or to compare it with the current version.

To answer a request for changes, edit your copy of the version, and submit it again under the same **Key**.

If an image or a data file that the module uses changes after it was submitted, the version can't be approved, because it was not tested with the new file.
Submit it again.

## Testing a version

Test each version in three ways.
They find different mistakes, so one doesn't replace another.

| Test | Good at finding | Can miss |
| ---- | --------------- | -------- |
| **AI review** | Wrong factors, swapped variables, missing limits, and clauses that don't match the code | Mistakes in the AI's own knowledge of the code |
| **AI e2e testing** | Wrong results, errors, and inputs that nobody thought of | A wrong expected value that both the module and the test use |
| **Human testing** | Results that make no engineering sense, and unclear reports | Rare combinations of inputs |

You can use the [agent chat](desktop-app.md#agent-chat) of the desktop app or an AI extension in VS Code for the first two.

!!! warning
    The AI provider receives the content of the files that the agent reads. Check that your firm allows this before you use it on confidential work.

### AI review

The AI reads the module without running it.
Start a new conversation, so that it doesn't repeat the assumptions of the one that wrote the module.
Ask it to compare each formula with its source, and give it the text of the code clauses if you can:

```text
Review this CalcpadCE module as a structural engineer. Do not edit it.
For each formula, state the code clause it comes from, and check the factors,
the units, the limits of validity, and what happens at the limits.
Check that every input is used, and that wrong inputs are reported.
List each problem with its line, why it is wrong, and how sure you are.
```

For a new version, save a copy of the current version too, and ask for each difference and whether it changes a result.

Check each finding yourself against the source.
An AI can report a correct formula as wrong, and can miss a wrong one.

### AI e2e testing

End-to-end (e2e) testing runs the module the way a calculation would, and compares the results with known ones.
Ask the AI to write a test worksheet that includes the submitted version by its **ID**, so that the test runs exactly what is approved:

```calcpad
#include {s3:my-lib}/steel/<ID>
'Example 4.1 of the design guide
M_exp = 41.6kN*m
M = M_max(20kN/m; 4.08m)
#if abs(M - M_exp) ≤ 0.01*M_exp
    'Example 4.1: <b>pass</b>
#else
    'Example 4.1: <b class="err">FAIL</b>
#end if
```

Ask for tests of:

- **Published examples** — from the code, a design guide, or a textbook, with the source and page next to each expected value.
- **Limits** — just below, at, and just above each limit where the formula changes.
- **Every branch** — inputs that reach each `#if`, `#else if`, and `#else`.
- **Units** — the same case in other units gives the same result.
- **Wrong inputs** — zero, negative, and missing values give a clear message, not a result.
- **The version before** — the same inputs give the same results, except where the change is intended.

Then have the AI run the worksheet, and fix the test, not the expected value, if something fails.
Check that the expected values come from the source, and were not taken from the module's own results.

Keep the test worksheet in the bucket, for example in a `tests` folder, and run it again for the next version.

### Human testing

An engineer who knows the subject uses the module like a colleague would:

1. Work through at least one real case by hand or with other software, and compare the results, including intermediate ones.
2. Change one input at a time, and check that the result moves the way you expect.
3. Read the report as a reviewer would. Check the units, the clause references, the images, and the messages for a failed check.
4. Read the findings of the AI review and the AI tests, and check that each one was solved or explained.

## What to write in the note

The note is kept with the version, also after it is approved.
Write enough for someone to repeat the test:

```text
AI review: 2 findings, both fixed in this version.
AI e2e: tests/beam-tests.cpd, 14 of 14 pass. Examples 4.1 to 4.4 of the design guide.
By hand: 6 m beam of job 1042, M and V within 0.5%.
```

Different people can do different tests, and each adds their own result and note.

## What the vetting checks

Before approving the vetting of a version, check that:

- All three kinds of tests were done for this version, and their notes say how.
- The tests cover the whole range the module says it supports.
- The sources and editions of the codes are stated in the module.
- The limits of the module are stated, and it reports inputs outside them.
- Each change from the version before is intended.

## See also

- [S3 Server](s3-server.md) · [Linter and Diagnostics](linter.md) · [Working with Files](working-with-files.md)
