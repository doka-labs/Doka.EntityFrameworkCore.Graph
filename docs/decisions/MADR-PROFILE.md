# Doka Graph MADR profile

This repository uses MADR 4.0.0 with Doka MADR Enterprise Profile 1.0.
The complete format and status contract follows below. The
[index](README.md) identifies the current status of every record; the
[template](adr-template.md) is the starting point for another decision.
Existing proposed records remain proposals. Accepted records remain
binding even while implementation evidence is pending. Repository
integration alone changes neither status nor the meaning of a contract.
No generator, validator framework or automatic build/CI gate is required
by this documentation profile.

Decision prose records the accountable people, actual approval history and
evidence without authorship attribution to an implementation assistant or model.
Invalid approvals and their retractions remain visible as facts.

Implementation evidence is recorded independently of design acceptance.
Authorized implementation may include technical choices and their recorded rationale;
implementation authorization does not imply formal decision acceptance.
Technical proposals remain `proposed` until the responsible decision-maker
explicitly accepts them. The [decision audit](decision-audit.md) records the
origin and any correction. Accepted user contracts retain their original history.

## Decision documentation with MADR 4.0

All decisions relevant to the project are documented permanently in the
project repository under `docs/decisions/` as Architecture Decision Records.
MADR 4.0.0 and the complete format and content contract of
Doka MADR Enterprise Profile 1.0 are binding. The profile name and
`doka-profile-version` identify the shared document format;
they do not establish product affiliation. The additional metadata,
status rules, and required sections are extensions of the Doka profile;
they are not presented as requirements of the unmodified MADR standard.

Relevant decisions include, in particular, architecture and
responsibilities, public API and behavioral contracts,
mapping and storage layout, provider differences, transactions and
consistency, as well as algorithms, optimizations, and their prerequisites.
Deliberately accepted limitations and tradeoffs involving maintainability,
performance, and memory consumption are also relevant. Each record addresses
a clearly bounded decision question. Related provisions may form one record
if their individual statements and origins remain traceable.

### Format and required content

- Files use `D-NNN-lowercase-version-safe-slug.md`; the slug
  contains only ASCII lowercase letters, digits, hyphens, and
  version dots. The filename, metadata ID, and H1
  `# D-NNN -- Short decision title` agree.
  IDs start at `D-001`, are unique and consecutive, and are not reassigned
  or renumbered after entering the merged repository history.
  The corpus includes a linked `README.md` index,
  a `MADR-PROFILE.md`, and a complete `adr-template.md`.
- Each record starts with the thirteen flat YAML keys in
  this order: `id`, `status`, `date`, `decision-makers`,
  `consulted`, `informed`, `scope`, `supersedes`, `superseded-by`,
  `amends`, `amended-by`, `madr-version`, `doka-profile-version`.
  The version values are `"4.0.0"` and `"1.0"`. Additional or
  nested metadata is not introduced. The title appears in the H1.
- `decision-makers` names the people who are actually accountable
  for the respective project. `consulted` names participants who were
  actually consulted and remains empty unless they are actually named.
  `informed` is always exactly `["@doka-labs/core-maintainers"]` and identifies
  the required audience. These entries establish neither approval
  nor that notification has occurred.
- Records use ASCII, LF, and a final newline.
  A blank line precedes every heading.

Replace the placeholders in the following structural example
with the actual values when writing a record:

```yaml
---
id: D-NNN
status: proposed
date: YYYY-MM-DD
decision-makers: ["Full name"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Clearly bounded decision question"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---
```

Each field occurs exactly once. ID, status, date, scope, and
profile versions are nonempty scalar values. The participant and
relationship fields are single-line lists of unique entries.
`decision-makers` is nonempty; `consulted` and the relationship lists
may be empty. `informed` is exactly `["@doka-labs/core-maintainers"]`
and must not be empty. Relationships contain only ADR IDs.
`date` uses a valid calendar date in `YYYY-MM-DD` format.

The frontmatter is the sole source of current metadata. Status, date,
and scope are not repeated in the body as a labeled metadata block.
An additional `original record metadata` migration block is prohibited.
Historical changes belong in Decision History;
implementation details belong in More Information or Implementation References.

The complete section hierarchy is binding. Each fixed section
occurs exactly once at the level shown and in this order;
headings in example code blocks do not count as record sections:

```text
## Context and Problem Statement
## Decision Drivers
## Considered Options
## Decision Outcome
### Consequences
### Confirmation
## Pros and Cons of the Options
### Exact first considered option
### Exact second considered option
## More Information
### Re-evaluation Triggers
### Decision History
### Implementation References
### Sources
```

Each required section contains meaningful content. At least two
credible alternatives are evaluated, each with actual advantages and
disadvantages. Each option has exactly one H3 section with the same name,
in the same order. `Decision Outcome` uses
`Chosen option: "Exact option title", because ...`; the option name matches
an entry under `Considered Options`. Each option and `Consequences`
contain at least one `Good, because ...` entry and one
`Bad, because ...` entry. Rationales identify specific effects on
the decision criteria.

`Confirmation` describes reproducible checks with expected results
and relevant negative or boundary cases. Listed verification steps
remain distinguishable from evidence already produced.
For trigger-dependent implementation, the record states verifiably
whether the observable trigger has already occurred. If it has occurred,
the confirmation procedure then required must be applied and its result
supported by evidence. If it has not yet occurred, that state and the
procedure required later remain apparent.
Review approval alone does not confirm implementation.
This does not require a new automated gate.

`Re-evaluation Triggers` identifies specific conditions for a new
assessment. `Implementation References` links the relevant repository
artifacts that actually exist; pending implementation and evidence
are identified explicitly.

### Status, history, and sources

The status values have the following meanings:

| Status | Meaning |
| --- | --- |
| `proposed` | A proposal for review; not yet binding. |
| `accepted` | Accepted by the accountable people; required implementation confirmation may still be pending. |
| `implemented` | Accepted and confirmed by appropriate implementation evidence. |
| `rejected` | Reviewed and rejected before acceptance; was not binding. |
| `deprecated` | Still historically relevant, but no longer recommended. |
| `superseded` | Replaced by at least one named successor. |

Only these status transitions are permitted:

- `proposed -> accepted`
- `proposed -> rejected`
- `accepted -> implemented`
- `accepted -> deprecated`
- `accepted -> superseded`
- `implemented -> deprecated`
- `implemented -> superseded`

Existing code, a compilation check, or a passing test does not grant
approval. A rationale written after an existing implementation also
requires evidence of acceptance.

An explicitly delegated technical implementation decision may be accepted
after source/design review. The accountable project person remains named
as the commissioning and decision authority; the executing actor,
delegation scope, and actual acceptance date are recorded in the history.
This does not claim individual personal approval of every detail or
completed runtime qualification. Evidence of that qualification belongs
to separate implementation confirmation; personal code review and
commit approval remain separate steps.

The metadata contains the current state. `Decision History`
documents recording, evidenced acceptance, status changes, and
significant later adjustments as dated list entries:

```text
- YYYY-MM-DD: Decision recorded with status proposed.
- YYYY-MM-DD: Status changed from <old> to <new>.
- YYYY-MM-DD: Rationale, review, or other evidenced event.
```

The first entry uses the recording phrase shown, and its date
matches `date`. All dates are valid and in nondecreasing chronological
order. Status changes use the phrase shown exactly; additional
rationales may have their own dated entries.
The complete status chain is valid and ends at the current metadata status.

Later changes or profile migrations do not overwrite the recording date;
their dates are added as separate events.
When a previously decided matter is added later, the actual recording
date and the evidenced earlier approval remain separately identifiable.
Historical dates, approvals, and implementation states are not fabricated.

Actual replacements and amendments use the reciprocal relationships
`supersedes` / `superseded-by` and `amends` / `amended-by`, respectively.
All IDs resolve to existing records; self-references are prohibited.
A replacement sets the old record to `superseded`
and names its successor in `superseded-by`. Conversely,
each record with status `superseded` requires at least one such successor.

An `amends` relationship supplements a record that remains valid and does
not change its status merely through that relationship. Both sides of a
relationship and their histories are maintained together. Content changes
receive a history entry. Ordinary topical references remain normal links
and do not create a fabricated amendment or replacement.

External claims are checked against appropriate primary sources.
External URLs appear in the record only under `Sources`.
Each entry uses the following structure with a title, direct source
address, primary-source designation, and actual retrieval date;
the line shows a concrete format example:

```text
- [MADR 4.0.0 full template](https://github.com/adr/madr/blob/4.0.0/template/adr-template.md) (primary source; retrieved 2026-10-28)
```

Versioned contracts use sources with matching versions.
The retrieval date identifies the actual verification of the claim and
is distinct from the ADR's recording date. The source and publisher must
be authoritative for the specific claim; format compliance alone does
not confirm its correctness.

Decisions that are entirely internal to the repository use exactly this instead:

```text
- No external sources; repository evidence only.
```

This marker is not mixed with external sources. Local implementation
and test evidence appears under Implementation References as
resolvable repository references.

### Existing decisions and ongoing maintenance

Project decisions that have already been accepted but are still documented
outside the repository are transferred to this ADR corpus in full and in
a self-contained form before implementation of the affected areas.
Context, requirements, alternatives, tradeoffs, outcome, and relevant
limitations are documented in the repository itself. This includes the
present decision establishing the documentation standard. Previously
confirmed decisions remain accepted; adding API proposals that are ready
for review does not automatically make them accepted decisions. The
mapping preserves all relevant component contracts, sources, and open
comparison assignments. Internal mappings to prior review documents
remain in the working files; they are not added as references in the
product repository.

New relevant decisions are documented with their respective design or
the associated change. An ADR explains the decision, alternatives, and
consequences and references the authoritative contracts, guides, and
evidence. Their full content is not recreated as a second independently
maintained version. Nonobvious local implementation rationales retain
their why-comment in the code and reference the relevant ADR when needed.

### Self-contained repository documentation and accessible sources

All content in the project repository must be understandable and
verifiable by repository readers without access to the private working
environment. This also applies to ADRs, standards, guides, examples, and
comments.

All authored project content in the repository uses US English, including
documentation, ADRs, source code identifiers, comments, examples, and
user-facing text. German is permitted only in conversation and in
Markdown files outside project repositories.

- Repository-internal references use relative paths and resolve within
  the product repository. Relevant contracts and rationales are
  maintained there in full at their authoritative documentation location.
- External primary sources are explicitly allowed. Their links must be
  accessible to repository readers independently of private working
  files, for example as a public specification, paper, official
  documentation, or public source repository. The MADR profile's source
  rules remain in effect.
- References to the review folder, private planning Markdown files,
  local neighboring-repository files, temporary agent artifacts, or
  exclusively internal working files are prohibited in the product
  repository. This also applies to absolute local documentation paths
  and file URLs, as well as metadata, comments, or footnotes used as an
  indirect reference path.
- When transferring content, the required material is incorporated into
  the appropriate repository documentation and external claims are
  supported by accessible primary sources. The required decision context
  must not remain solely in the private source file. Verification covers
  both resolvable links and self-contained content.

Internal provenance mappings may remain in private working documents.
Repository documentation does not require these documents to understand
or verify its claims.

Official, independently accessible primary sources are referenced with
the specific document and relevant sections. Whether full original texts
are additionally included in the repository is a separate project
decision subject to the applicable terms of use. Such inclusion is not
a prerequisite for reliable references.

The format and content standard applies independently of additional
tools. This does not commission ADR validators, generated JSON indexes,
CI/build gates, or a Python framework. Additional tools and their
integration require an appropriate, explicitly commissioned scope of work.

## Primary sources and reuse

The structure is adopted from MADR 4.0.0 under its CC0-1.0 alternative.
The additional profile rules are project-specific requirements and are
not attributed to the unmodified upstream template.

- [MADR 4.0.0 full template](https://github.com/adr/madr/blob/4.0.0/template/adr-template.md) (primary source; retrieved 2026-10-28)
- [MADR 4.0.0 license](https://github.com/adr/madr/blob/4.0.0/LICENSE) (primary source; retrieved 2026-10-28)
