-- How many AI requests each person made each day, for the limit per person and the usage she can see (PLAN-1.0 E). The hub counts per app, not per person, so the
-- server counts itself. Only numbers, never a text.
create table ai_usage_person (
    person_id uuid not null,
    day date not null,
    requests integer not null default 0,
    failures integer not null default 0,
    primary key (person_id, day)
);
create index ai_usage_person_day on ai_usage_person (day);
