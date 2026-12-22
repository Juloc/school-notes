-- Made-up data for the walkthrough and the pictures (nothing real): five subjects, eight notebooks with different covers, a few pages with handwriting and a stroke or two, a school day around now (a block over, one lesson running,
-- the next one, a cancelled one, a test in 17 days) and 14 cards due in the test's subject. The walkthrough runs this with psql once the test account exists; the person is the first one of the table.
do $$
declare
    me uuid := (select id from users order by created_at limit 1);
    n bigint := (select coalesce(max(seq), 0) from entities);
    -- short codes, as a timetable writes them
    subjects text[][] := array[['BHF Berufliches Handeln','#0a84ff'],['Deutsch','#30b0c7'],['Pädagogik','#34c759'],['BEF I','#ff2d55'],['EBG','#af52de']];
    -- title, subject (-1: loose), template, its colour, days since the last change
    books text[][] := array[
        ['BHF – Fallbeispiele','0','mesh','#e0a95a','0'],['BHF – Anleitung','0','waves','#0a84ff','2'],
        ['Deutsch – Märchen','1','terrazzo','#30b0c7','3'],['Deutsch – Aufsatz','1','bauhaus','#c9708f','6'],
        ['Pädagogik','2','stripes','#34c759','1'],['BEF I – Gespräche','3','sunset','#ff2d55','9'],['EBG – Notizen','4','leaves','#af52de','12'],['Loses Blatt','-1','gingham','#8e8e93','20']];
    i int; j int; sid uuid; nid uuid; pid uuid; changed timestamptz;
    sub_ids uuid[] := array[]::uuid[];
    local_day timestamp := date_trunc('day', now() at time zone 'Europe/Berlin');
begin
    for i in 1..5 loop
        sid := gen_random_uuid(); sub_ids := sub_ids || sid; n := n + 1;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
        values ('subject', sid, null, jsonb_build_object('name', subjects[i][1], 'color', subjects[i][2], 'symbol', 'book', 'sort', i), false, n, me);
    end loop;
    for i in 1..8 loop
        nid := gen_random_uuid(); n := n + 1;
        changed := now() - (books[i][5] || ' days')::interval - interval '5 minutes';
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
        values ('notebook', nid, case when books[i][2]::int >= 0 then sub_ids[books[i][2]::int + 1] else null end,
                jsonb_build_object('title', books[i][1], 'type', 'pages', 'template', 'ruled', 'createdAt', (now() - interval '40 days')::text,
                                   'cover', jsonb_build_object('style', 'template', 'colorA', books[i][4], 'colorB', books[i][4], 'template', books[i][3], 'title', 'label')), false, n, me, changed);
        for j in 1..(2 + i) loop
            pid := gen_random_uuid(); n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
            values ('page', pid, nid, jsonb_build_object('sort', lpad(j::text, 4, '0'), 'recognizedText', 'Fallbeispiel Seite ' || j || ': beobachten und beschreiben'), false, n, me, changed);
            n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
            values ('stroke', gen_random_uuid(), pid, jsonb_build_object('tool', 'pen', 'color', '#1d3a8a', 'width', 2.5,
                    'points', jsonb_build_array(jsonb_build_object('x', 60, 'y', 80 + j * 6), jsonb_build_object('x', 250, 'y', 120 + j * 9), jsonb_build_object('x', 420, 'y', 90))), false, n, me, changed);
        end loop;
    end loop;
    -- 14 cards due (from yesterday back) in Pädagogik and three that are not yet
    for i in 1..17 loop
        n := n + 1;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
        values ('card', gen_random_uuid(), sub_ids[case when i <= 14 then 3 else 1 end],
                jsonb_build_object('front', 'Frage ' || i, 'back', 'Antwort ' || i,
                                   'schedule', jsonb_build_object('due', to_char((now() + (case when i <= 14 then -i else i end || ' days')::interval) at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'))), false, n, me);
    end loop;
    -- a source of its own: the import empties 'timetable' 20 seconds after the start when no address is configured
    insert into calendar_events (source, uid, starts_at, ends_at, summary, location, cancelled)
    -- two single periods of one block (shown as one row), the running lesson, the next one
    values ('walkthrough', 'walk-past-1', greatest(now() - interval '150 minutes', local_day at time zone 'Europe/Berlin'),
                                          greatest(now() - interval '105 minutes', (local_day + interval '1 minute') at time zone 'Europe/Berlin'), 'BEF I', 'Raum 1.12', false),
           ('walkthrough', 'walk-past-2', greatest(now() - interval '105 minutes', (local_day + interval '1 minute') at time zone 'Europe/Berlin'),
                                          greatest(now() - interval '60 minutes', (local_day + interval '2 minutes') at time zone 'Europe/Berlin'), 'BEF I', 'Raum 1.12', false),
           ('walkthrough', 'walk-now', now() - interval '15 minutes', now() + interval '30 minutes', 'BHF', 'Raum 2.14', false),
           ('walkthrough', 'walk-next', now() + interval '45 minutes', now() + interval '90 minutes', 'D', 'Raum 1.03', false),
           -- cancelled, later today (never past 23:00 of the school's day)
           ('walkthrough', 'walk-cancelled', least(now() + interval '3 hours', (local_day + interval '23 hours') at time zone 'Europe/Berlin'),
                                             least(now() + interval '3 hours 45 minutes', (local_day + interval '23 hours 45 minutes') at time zone 'Europe/Berlin'), 'EBG', 'Raum 0.07', true),
           -- the next school day, shown once today is over or when there is nothing today
           ('walkthrough', 'walk-day-1', (local_day + interval '1 day 7 hours 50 minutes') at time zone 'Europe/Berlin', (local_day + interval '1 day 9 hours 20 minutes') at time zone 'Europe/Berlin', 'BHF', 'Raum 2.14', false),
           ('walkthrough', 'walk-day-2', (local_day + interval '1 day 9 hours 40 minutes') at time zone 'Europe/Berlin', (local_day + interval '1 day 11 hours 10 minutes') at time zone 'Europe/Berlin', 'D', 'Raum 1.03', false),
           ('walkthrough', 'walk-test', (local_day + interval '17 days 9 hours') at time zone 'Europe/Berlin', (local_day + interval '17 days 10 hours 30 minutes') at time zone 'Europe/Berlin', 'Klassenarbeit Pädagogik', 'Raum 2.14', false);
    -- tasks, all made up: title, kind, subject (-1: none), due in days from today, time, number of steps, steps done, done days ago (empty: open), note
    for i in 1..9 loop
        declare
            t jsonb := '[
                ["Text „Bindung“ lesen, 3 Fragen","homework",4,0,"13:50",0,0,null,null],
                ["Beobachtungsbogen ausdrucken","homework",0,-1,null,0,0,null,null],
                ["Lied mit Bewegung aussuchen","homework",3,2,null,0,0,null,null],
                ["Klassenarbeit Deutsch vorbereiten","test",1,4,"09:40",5,2,null,null],
                ["Angebot mit Klanggeschichte","paper",3,12,null,6,1,null,"Ablauf mit Material und Ziel, höchstens drei Seiten."],
                ["Arbeitsblatt „Vorurteile“","homework",2,6,null,0,0,null,null],
                ["Praxisbericht, Teil 2","paper",-1,30,null,4,0,null,null],
                ["Vokabeln wiederholen","learn",1,9,null,0,0,null,null],
                ["Elternbrief entwerfen","homework",0,-3,null,0,0,2,null]]'::jsonb -> (i - 1);
        begin
            n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
            values ('task', gen_random_uuid(), null, jsonb_strip_nulls(jsonb_build_object('title', t ->> 0, 'kind', t ->> 1,
                    'subject', case when (t ->> 2)::int >= 0 then sub_ids[(t ->> 2)::int + 1]::text end,
                    'due', to_char(local_day + ((t ->> 3)::int || ' days')::interval, 'YYYY-MM-DD'), 'time', t ->> 4,
                    'steps', (select coalesce(jsonb_agg(jsonb_build_object('id', gen_random_uuid()::text, 'text', (array['Thema festlegen','Material sammeln','Ablauf schreiben','Proben','Reflexion planen','Abgeben'])[k], 'done', k <= (t ->> 6)::int) order by k), '[]'::jsonb)
                              from generate_series(1, (t ->> 5)::int) k),
                    'doneAt', case when t ->> 7 is not null then to_char((now() - ((t ->> 7) || ' days')::interval) at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') end,
                    'note', t ->> 8)), false, n, me);
        end;
    end loop;
    -- the numbers above were given by hand: the sequence goes on after them, else the first change in the app meets one of them
    perform setval('change_seq', greatest((select coalesce(max(seq), 1) from entities), 1));
end $$;
