-- A page that leaves a notebook that is shared (the owner moves it to another notebook): the recipients of the share must be told, or the page stays on their devices.
-- One row per leaving, with its place in the order of changes; the pull of a recipient answers it with a deletion of the page. Additive only.
create table page_departures (
    page_id uuid not null,
    notebook_id uuid not null,
    owner_id uuid not null,
    seq bigint not null
);
create index page_departures_notebook on page_departures (notebook_id, seq);
