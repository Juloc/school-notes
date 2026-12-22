-- Made-up data for the walkthrough and the pictures (nothing real): five subjects, eight notebooks with different covers, a few pages with handwriting and a stroke or two, one notebook of 42 written pages (at the end), a timetable around now (a lesson running,
-- the next one, a cancelled one, a test in 17 days) and 14 cards due. The walkthrough runs this with psql once the test account exists; the person is the first one of the table.
do $$
declare
    me uuid := (select id from users order by created_at limit 1);
    n bigint := (select coalesce(max(seq), 0) from entities);
    subjects text[][] := array[['Mathe','#0a84ff'],['Deutsch','#30b0c7'],['Pädagogik','#34c759'],['Praxis','#ff2d55'],['Musik','#af52de']];
    -- title, subject (-1: loose), template, its colour, days since the last change
    books text[][] := array[
        ['Mathe – Bruchrechnung','0','mesh','#e0a95a','0'],['Mathe – Geometrie','0','waves','#0a84ff','2'],
        ['Deutsch – Märchen','1','terrazzo','#30b0c7','3'],['Deutsch – Aufsatz','1','bauhaus','#c9708f','6'],
        ['Pädagogik','2','stripes','#34c759','1'],['Praxisbericht','3','sunset','#ff2d55','9'],['Lieder','4','leaves','#af52de','12'],['Loses Blatt','-1','gingham','#8e8e93','20']];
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
            values ('page', pid, nid, jsonb_build_object('sort', lpad(j::text, 4, '0'), 'recognizedText', 'Bruchrechnung Seite ' || j || ': Zähler und Nenner, gleichnamig machen'), false, n, me, changed);
            n := n + 1;
            insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
            values ('stroke', gen_random_uuid(), pid, jsonb_build_object('tool', 'pen', 'color', '#1d3a8a', 'width', 2.5,
                    'points', jsonb_build_array(jsonb_build_object('x', 60, 'y', 80 + j * 6), jsonb_build_object('x', 250, 'y', 120 + j * 9), jsonb_build_object('x', 420, 'y', 90))), false, n, me, changed);
        end loop;
    end loop;
    -- 14 cards due (from yesterday back) and three that are not yet
    for i in 1..17 loop
        n := n + 1;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
        values ('card', gen_random_uuid(), sub_ids[1 + i % 3],
                jsonb_build_object('front', 'Frage ' || i, 'back', 'Antwort ' || i,
                                   'schedule', jsonb_build_object('due', to_char((now() + (case when i <= 14 then -i else i end || ' days')::interval) at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'))), false, n, me);
    end loop;
    -- a source of its own: the import empties 'timetable' 20 seconds after the start when no address is configured
    insert into calendar_events (source, uid, starts_at, ends_at, summary, location, cancelled)
    values ('walkthrough', 'walk-now', now() - interval '15 minutes', now() + interval '30 minutes', 'Mathematik', 'Raum 2.14', false),
           ('walkthrough', 'walk-next', now() + interval '45 minutes', now() + interval '90 minutes', 'Deutsch', 'Raum 1.03', false),
           -- cancelled, later today (never past 23:00 of the school's day)
           ('walkthrough', 'walk-cancelled', least(now() + interval '3 hours', (local_day + interval '23 hours') at time zone 'Europe/Berlin'),
                                           least(now() + interval '3 hours 45 minutes', (local_day + interval '23 hours 45 minutes') at time zone 'Europe/Berlin'), 'Musik', 'Raum 0.07', true),
           ('walkthrough', 'walk-test', (local_day + interval '17 days 9 hours') at time zone 'Europe/Berlin', (local_day + interval '17 days 10 hours 30 minutes') at time zone 'Europe/Berlin', 'Klassenarbeit Pädagogik', 'Raum 2.14', false);
end $$;
-- A notebook of 42 pages with five named bookmarks, a few headings and handwriting on every page (invented), for the reading view: page 7 was changed last.
-- The letters are single strokes on a small grid (x 0 to 4, y 0 to 8, the baseline at 6), written on the ruled lines with a slant and a little unevenness.
do $$
declare
    me uuid := (select id from users order by created_at limit 1);
    n bigint := (select coalesce(max(seq), 0) from entities);
    glyphs jsonb := '{"a":"32 22 12 03 05 16 26 35;32 36","b":"00 06;04 13 23 34 35 26 16 05","c":"33 22 12 03 05 16 26 35","d":"30 36;33 22 12 03 05 16 26 35","e":"04 34 33 22 12 03 05 16 26 35","f":"30 20 11 16;02 22","g":"33 22 12 03 04 15 25 34;32 37 28 18 07","h":"00 06;04 13 23 34 36","i":"02 06;00 01","j":"22 27 18 07;20 21","k":"00 06;32 05;14 36","l":"00 05 16","m":"02 06;03 12 22 23 26;23 32 42 43 46","n":"02 06;03 12 22 33 36","o":"12 22 33 35 26 16 05 03 12","p":"02 08;03 12 22 33 35 26 16 05","q":"32 38;33 22 12 03 05 16 26 35","r":"02 06;04 13 22 32","s":"33 22 12 03 14 24 35 26 16 05","t":"10 15 26 36;02 22","u":"02 05 16 26 35;32 36","v":"02 16 32","w":"02 16 23 36 42","x":"02 36;32 06","y":"02 15 25 34;32 37 28 18 07","z":"02 32 06 36","ä":"32 22 12 03 05 16 26 35;32 36;10 11;30 31","ö":"12 22 33 35 26 16 05 03 12;10 11;30 31","ü":"02 05 16 26 35;32 36;10 11;30 31","ß":"07 01 10 20 31 32 13 23 34 35 26 16","A":"06 20 46;13 33","B":"00 06 26 35 34 23 03;00 20 31 32 23","C":"41 30 10 01 05 16 36 45","D":"00 06 26 45 41 20 00","E":"30 00 06 36;03 23","F":"30 00 06;03 23","G":"41 30 10 01 05 16 36 45 43 23","H":"00 06;40 46;03 43","I":"00 20;10 16;06 26","J":"30 35 26 16 05","K":"00 06;40 03;12 46","L":"00 06 36","M":"06 00 23 40 46","N":"06 00 46 40","O":"10 30 41 45 36 16 05 01 10","P":"06 00 30 41 42 33 03","Q":"10 30 41 45 36 16 05 01 10;24 47","R":"06 00 30 41 42 33 03;23 46","S":"41 30 10 01 02 13 33 44 45 36 16 05","T":"00 40;20 26","U":"00 05 16 36 45 40","V":"00 26 40","W":"00 16 22 36 40","X":"00 46;40 06","Y":"00 23 40;23 26","Z":"00 40 06 46","Ä":"06 21 46;13 33;00 01;40 41","Ö":"11 31 42 45 36 16 05 02 11;10 10;30 30","Ü":"01 05 16 36 45 41;10 10;30 30","0":"10 30 41 45 36 16 05 01 10","1":"11 20 26;16 36","2":"01 10 30 41 42 06 46","3":"01 10 30 41 42 33 13;33 44 45 36 16 05","4":"30 04 44;30 36","5":"40 00 02 32 43 45 36 06","6":"30 10 01 05 16 36 45 44 33 03","7":"00 40 16","8":"13 02 01 10 30 41 42 33 13 04 05 16 36 45 44 33","9":"43 13 02 01 10 30 41 45 36 16",".":"06 06",",":"16 07",":":"03 03;06 06","-":"03 23","!":"00 04;06 06","?":"01 10 30 41 42 23 24;26 26","(":"20 11 15 26",")":"00 11 15 06","/":"06 30","+":"14 34;23 25","=":"02 32;04 34",">":"02 24 06","<":"22 04 26"}';
    pages jsonb := '[["Grundbegriffe","Entwicklung = Veränderung","über die ganze Lebenszeit","Reifung - von innen","Lernen - durch Erfahrung","Sozialisation"],["Fragen zur Stunde","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Reifung und Lernen","Neugier wecken","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Beispiel Bauecke","Merksatz für morgen","Neugier wecken"],["Kinder lernen im Spiel","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Zeit lassen und zusehen","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Piaget - 4 Stufen","1. sensomotorisch (0-2)","2. präoperational (2-7)","3. konkret (7-11)","4. formal (ab 11)","Assimilation + Akkommodation!"],["Mitschrift vom Montag","Kleine Schritte","Zeit lassen und zusehen"],["Assimilation","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Neugier wecken","Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Akkommodation","Fragen zur Stunde","Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Spiel und Sprache","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Fragen zur Stunde","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Wygotski","Lernen mit anderen","Zone der nächsten","Entwicklung: was mit","Hilfe schon gelingt","Sprache als Werkzeug"],["Beispiel Bauecke","Merksatz für morgen","Neugier wecken"],["Zone der Entwicklung","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Zeit lassen und zusehen","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Rituale geben Halt","Zeit lassen und zusehen","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Mitschrift vom Montag","Kleine Schritte","Zeit lassen und zusehen"],["Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Neugier wecken","Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Bindungstheorie","Bowlby und Ainsworth","sicher gebunden","unsicher - vermeidend","unsicher - ambivalent","desorganisiert"],["Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Feinfühligkeit","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Fragen zur Stunde","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Merksatz für morgen","Neugier wecken","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Beispiel Bauecke","Merksatz für morgen","Neugier wecken"],["Kinder lernen im Spiel","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Fremde Situation","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Rituale geben Halt","Zeit lassen und zusehen","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Mitschrift vom Montag","Kleine Schritte","Zeit lassen und zusehen"],["Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Neugier wecken","Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Kleine Schritte","Fragen zur Stunde","Gefühle benennen","Beispiel Bauecke","Kleine Schritte","Zeit lassen und zusehen"],["Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Übungen","Nenne die vier Stufen.","Was ist Assimilation?","Ein Beispiel aus der","Praxis: Turm bauen.","Wer hilft, wann?"],["Fragen zur Stunde","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Merksatz für morgen","Neugier wecken","Kinder lernen im Spiel","Beobachtung im Kindergarten","Rituale geben Halt","Fragen zur Stunde"],["Beispiel Bauecke","Merksatz für morgen","Neugier wecken"],["Kinder lernen im Spiel","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"],["Zeit lassen und zusehen","Spiel und Sprache","Mitschrift vom Montag","Merksatz für morgen","Neugier wecken"]]';
    heads jsonb := '{"3":"Reifung und Lernen","9":"Assimilation","11":"Akkommodation","17":"Zone der Entwicklung","25":"Feinfühligkeit","30":"Fremde Situation"}';
    marks jsonb := '{"1":"Grundbegriffe","7":"Piaget","15":"Wygotski","23":"Bindungstheorie","37":"Übungen"}';
    nid uuid := gen_random_uuid(); pid uuid; changed timestamptz; line text; letter text; path text; point text; points jsonb;
    j int; l int; i int; at_x numeric; base numeric; width numeric; lean numeric;
begin
    n := n + 1;
    insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
    values ('notebook', nid, (select id from entities where kind = 'subject' and owner_id = me and payload->>'name' = 'Pädagogik' limit 1),
            jsonb_build_object('title', 'Entwicklungspsychologie', 'type', 'pages', 'template', 'ruled', 'createdAt', (now() - interval '60 days')::text,
                               'cover', jsonb_build_object('style', 'template', 'colorA', '#34c759', 'colorB', '#34c759', 'template', 'mesh', 'title', 'label')), false, n, me, now() - interval '30 days');
    for j in 1..jsonb_array_length(pages) loop
        pid := gen_random_uuid(); n := n + 1;
        changed := case when j = 7 then now() - interval '3 minutes' else now() - (43 - j || ' days')::interval / 2 - interval '1 day' end;
        insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
        values ('page', pid, nid, jsonb_strip_nulls(jsonb_build_object('sort', lpad(j::text, 4, '0'), 'heading', heads->>(j::text), 'bookmarked', marks ? (j::text), 'bookmarkTitle', marks->>(j::text),
                'recognizedText', (select string_agg(value, ' ') from jsonb_array_elements_text(pages->(j - 1))))), false, n, me, changed);
        for l in 0..jsonb_array_length(pages->(j - 1)) - 1 loop
            line := pages->(j - 1)->>l;
            base := case when l = 0 then 88 else 88 + 56 + (l - 1) * 56 end;
            width := case when l = 0 then 3.1 else 2.6 end;
            at_x := 82;
            for i in 1..length(line) loop
                letter := substr(line, i, 1);
                if not glyphs ? letter then
                    at_x := at_x + 3.2 * width;
                    continue;
                end if;
                lean := sin(j * 7 + l * 13 + i * 3)::numeric;
                foreach path in array string_to_array(glyphs->>letter, ';') loop
                    points := '[]'::jsonb;
                    foreach point in array string_to_array(path, ' ') loop
                        points := points || jsonb_build_object('x', round(at_x + (substr(point, 1, 1)::int + (6 - substr(point, 2, 1)::int) * 0.22) * width + lean * 0.5, 1),
                                                               'y', round(base + (substr(point, 2, 1)::int - 6) * width + lean * 0.8 + sin(at_x / 60)::numeric, 1));
                    end loop;
                    if jsonb_array_length(points) = 2 and points->0 = points->1 then
                        points := jsonb_build_array(points->0, jsonb_build_object('x', (points->0->>'x')::numeric + 0.6, 'y', (points->0->>'y')::numeric + 0.6));
                    end if;
                    n := n + 1;
                    insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_at)
                    values ('stroke', gen_random_uuid(), pid, jsonb_build_object('tool', 'pen', 'color', case when l = 0 then '#8a2350' else '#1d3a8a' end, 'width', 1.5, 'points', points), false, n, me, changed);
                end loop;
                at_x := at_x + ((select max(substr(p, 1, 1)::int) from unnest(string_to_array(replace(glyphs->>letter, ';', ' '), ' ')) p) + 1.8) * width;
            end loop;
        end loop;
    end loop;
end $$;
