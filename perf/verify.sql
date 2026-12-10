-- Consistency checks after a load test, run against the database itself. Every check must find 0 violations:
-- if any does not, psql exits with an error (run with ON_ERROR_STOP) and perf/run.sh fails.
CREATE TEMP TABLE checks (check_name text, violations bigint);

INSERT INTO checks
SELECT 'wallet balance differs from the sum of its ledger', count(*)
FROM liveforge.wallets w
JOIN (SELECT player_id, currency, sum(amount) AS total FROM liveforge.ledger_entries GROUP BY player_id, currency) l
  ON l.player_id = w.player_id AND l.currency = w.currency
WHERE l.total <> w.balance;

INSERT INTO checks
SELECT 'purchase without exactly one matching ledger debit', count(*)
FROM liveforge.purchases p
WHERE (SELECT count(*) FROM liveforge.ledger_entries e WHERE e.reference_id = p.id AND e.amount = -p.price_amount) <> 1;

INSERT INTO checks
SELECT 'negative balance', count(*) FROM liveforge.wallets WHERE balance < 0;

INSERT INTO checks
SELECT 'accepted result with no leaderboard entry', count(*)
FROM liveforge.match_sessions WHERE status = 'Submitted' AND season_number IS NULL;

SELECT check_name, violations, CASE WHEN violations = 0 THEN 'ok' ELSE 'FAILED' END AS result FROM checks;

SELECT (SELECT count(*) FROM liveforge.players) AS players,
       (SELECT count(*) FROM liveforge.match_sessions WHERE status = 'Submitted') AS results_accepted,
       (SELECT count(*) FROM liveforge.match_sessions WHERE status = 'Rejected') AS results_rejected,
       (SELECT count(*) FROM liveforge.score_entries) AS ranked_players,
       (SELECT count(*) FROM liveforge.purchases) AS purchases,
       (SELECT count(*) FROM liveforge.ledger_entries) AS ledger_entries;

DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM checks WHERE violations > 0) THEN
    RAISE EXCEPTION 'consistency checks failed: see the table above';
  END IF;
END $$;
