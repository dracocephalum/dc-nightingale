<!--
  TEMPLATE - the rules of an organization: what only it decides. Copied
  into the organization's repository as docs/organization.md and filled
  there: every double-brace placeholder, every prompt comment answered and
  deleted, this comment deleted. It stays here afterwards, unchanged.

  agentics/rules/organization/organization.md, "What the organization's
  rules say", has what each heading holds and what is kept out: nothing
  the toolkit already says, and nothing of a communication with another
  party. A heading the organization has nothing to say under is deleted,
  not left empty. One it has not decided yet keeps its prompt comment
  until it has, with an entry in TODO.md: that is the one comment that may
  stay.

  The test for the whole: the next repository can be placed, and named,
  without asking. Each decision is written with its reason, and one that
  was weighed and not taken is written too.
-->

# The rules of {{ORGANIZATION_NAME}}

What this organization decides for every repository in it: what belongs
here, how it is grouped, and what it is called. How code is written,
reviewed and delivered is each repository's `AGENTS.md` to say, and is not
repeated here.

## What it is for

{{ONE_SENTENCE_PURPOSE}}

<!--
  Why these repositories are together, and under an organization and not
  their owner's account. What is kept out on purpose.
-->

## How its repositories are grouped

<!--
  The kinds of repository there are: a collection that holds many small
  things, a repository for one large thing. What decides which a new thing
  goes to. When a further group is made, and that none is made ahead of
  need.
-->

| Kind | Holds | Example |
|---|---|---|
| <!-- --> | <!-- --> | <!-- --> |

## Names

<!--
  One row for each thing that is named. What a name is never taken from: a
  host, an agency, another's product. Which names are final once released.
-->

| Named | Form | Example |
|---|---|---|
| a repository | <!-- --> | <!-- --> |
| a package | <!-- --> | <!-- --> |
| a namespace | <!-- --> | <!-- --> |

## What may be in it

<!--
  What a thing must be for it to be added: whose it is, under which terms,
  how complete. What is left out, and whether it may still be used here
  without being published.
-->

## Which way dependencies point

<!-- Which repositories may build on which, so that no two come to need each other. -->

## Adding a repository

<!--
  The steps, and who decides: where it is recorded here, the row it gets in
  the profile, what it sets in its own .agentics.yaml and AGENTS.md
  (agentics/rules/organization/organization.md, "A repository that belongs
  to one").
-->
