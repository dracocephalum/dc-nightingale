# Where facts live

Applies when writing a comment or a document, when a change to behaviour has
to be said somewhere, and when unsure whether something belongs in the code
or in a document. Language-neutral; a language's coding rules carry how its
doc comments are spelled and link here rather than repeat it.

Every fact about the code has one home. Anywhere else it is a pointer: a
heading named from a comment, a type named from a document. A fact said in
full twice drifts, and the reader cannot tell which copy is right.

## The homes

| The reader asks | Home | Shape |
|---|---|---|
| What does this do, promise, refuse | the declaration's doc comment | one to three sentences: inputs, result, failures, ordering, thread safety. Never the algorithm |
| How does it do it | the body, above the line that raises the question | a sentence on the trick, the lock, the literal, and the reason when it is local to that line |
| Why is it shaped this way | `DESIGN.md`, the seam; where the design is in parts, the part of the area, as [`../layout.md`](../layout.md), *A root document that has outgrown one read*, has it | the decision, its reason, the alternative rejected; it names the type that holds the how |
| What does an operator set, and to what by default | the options class, beside the setting; and a row of the component's `README.md` for the operator, who does not open the code | the default and its reason in the class; one table row a setting in the README, a copy kept on purpose and held equal to the class, by a test where there are many |
| What is owed, blocked or undecided | `TODO.md` | as [`../layout.md`](../layout.md), *Root documents*, says |
| How does it differ from the reference product | `VARIANCES.md`, where the repository has one | what the reference does, what this does, why |
| What is planned or deferred, or declined | `PLANNED.md`, `UNSUPPORTED.md`, where the repository has them | what it waits for, and the approach where one is decided; the reason it was set aside |
| What might be worth doing, with nothing decided | `IDEAS.md`, where the repository has one | the thought, and what would settle it. [`../layout.md`](../layout.md), *What is planned, and what is only an idea* |
| What comes next, in what order, and what waits for what | `ROADMAP.md`, where the repository has one; otherwise a list in `PLANNED.md` or `TODO.md` | a stage a paragraph, naming where its detail is; it may hold what no other document does yet. [`../layout.md`](../layout.md), *A roadmap, where the plan has outgrown its file* |
| What may be published of another's work, and under which terms | the plan until the package is built, then `DESIGN.md` | what the other party publishes and the repository's reading of it, never a communication with them. [`../derived-work.md`](../derived-work.md) |
| What does this word mean | the glossary, where the repository has one | one line |

The split in the first three rows is the one the language communities agree
on: the declaration's comment is the contract a caller reads without opening
the body, the algorithm is said inside the body where it can be checked
against the lines beside it, and a decision that spans types is a record of
its own, kept small because a large document is never kept up to date.

## Four rules

- **One home.** Before writing a paragraph anywhere, ask where it is already
  said. If somewhere, point there. If nowhere, the table says where it goes.
- **Same change.** A change to behaviour edits the fact's home in the same
  commit; a pointer to it needs no change. A comment or a paragraph about
  something removed is removed with it.
- **Short survives.** A doc comment past about six lines, or a seam past a
  page, is carrying another home's fact. Move the fact and leave the pointer.
  A document holds the detail only when it is the one place that detail can
  be: a setting's meaning, a decision's reason.
- **A pointer names something that exists.** A comment that names a heading,
  and a document that names a type, a member or a setting, are claims the
  scrub checks ([`../scrub.md`](../scrub.md), *No rule stated twice*).

## Said twice on purpose

**The test: if one copy changes, must the other change with it?** Where it
need not, the two are not one fact, and nothing has drifted. Where it must,
the second copy is a finding, unless one of the cases below keeps it; and a
copy that is kept points at its home wherever its reader can follow a link,
so that the change finds both.

| Kept because | As |
|---|---|
| Loading the home would cost more than the copy | a rule's one-line heading in a file read often, with the home a link away |
| Two readers arrive by two paths, and no file both read fits | the same step in the procedure of each of two operations |
| The words mean another thing where they stand | a term that one context narrows |
| A table or a list is read row by row | an item repeated in each row where "as above" would leave the row unread |
| Its reader does not follow links | a shim's description, a package's page on a registry, a profile shown by the host, a list for a reader that fetches files |
| It was made from one template | the header every copy of a template has; the template is the home |
| It is quoted, and must be word for word | an error message, a passage cited, the text of a licence, the words a check looks for |
| The files are built to one shape on purpose | the file for each host, each with the same sections |

## Smells

| Smell | What it usually means |
|---|---|
| A doc comment that walks through the steps of the method | the how, in the contract's place: move it into the body, beside the steps |
| A doc comment that explains why the system is built this way | a seam's reason: move it to `DESIGN.md` and name the seam |
| A design document that lists a type's members or a method's parameters | reference written by hand: the declarations already say it, and will keep saying it |
| A default value written in a comment, a design document and a README | copies of an operator's fact past the two kept on purpose: the options class is the home, the README row its one copy |
| The same paragraph, reworded, in two documents | one is the home; the other becomes a pointer, or goes |
| A pointer to a heading, a type or a setting that is not there | the home moved or was renamed, and the pointer was not in the same change |

Compacting a body of comments or documents that predates this rule follows
[`../optimize.md`](../optimize.md): list what each one states before and
after, name the new home of every fact that moved, and nothing is lost.
