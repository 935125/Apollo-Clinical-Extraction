# Alternative when source-table changes are prohibited

Request DBA approval for a separate results/history relation with exact note ID, OP, verified UHID association,
source hash/version, extraction ID, schema version, canonical JSONB, actor and committed timestamp.
Use a unique key on (note ID, OP, source version, extraction ID); retain previous versions and immutable Apollo runs.
The id type and foreign key must match the verified hospital catalog. Do not assume a text or integer FK.
No table creation, grants, procedure replacement or deployment is performed by this proposal or the application.

The implemented source-column strategy never overwrites a different result. A future DBA-approved history adapter
is required before switching to this alternative; it must not be enabled through an unreviewed table-name setting.
