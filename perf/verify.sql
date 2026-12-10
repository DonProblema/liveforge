-- Consistency checks after a load test. Every query must return zero rows / zero.
\echo 'Wallets whose balance differs from the sum of their ledger (expected: 0)'
SELECT count(*) AS inconsistent_wallets
FROM liveforge.wallets w
JOIN (SELECT player_id, currency, sum(amount) AS total FROM liveforge.ledger_entries GROUP BY player_id, currency) l
  ON l.player_id = w.player_id AND l.currency = w.currency
WHERE l.total <> w.balance;

\echo 'Purchases without exactly one matching ledger debit (expected: 0)'
SELECT count(*) AS purchases_without_single_debit
FROM liveforge.purchases p
WHERE (SELECT count(*) FROM liveforge.ledger_entries e WHERE e.reference_id = p.id AND e.amount = -p.price_amount) <> 1;

\echo 'Negative balances (expected: 0)'
SELECT count(*) AS negative_balances FROM liveforge.wallets WHERE balance < 0;

\echo 'Matches with a result but no leaderboard entry for their season (expected: 0)'
SELECT count(*) AS submitted_but_unrecorded FROM liveforge.match_sessions WHERE status = 'Submitted' AND season_number IS NULL;

\echo 'Totals'
SELECT (SELECT count(*) FROM liveforge.players) AS players,
       (SELECT count(*) FROM liveforge.match_sessions WHERE status = 'Submitted') AS results_accepted,
       (SELECT count(*) FROM liveforge.match_sessions WHERE status = 'Rejected') AS results_rejected,
       (SELECT count(*) FROM liveforge.score_entries) AS ranked_players,
       (SELECT count(*) FROM liveforge.purchases) AS purchases,
       (SELECT count(*) FROM liveforge.ledger_entries) AS ledger_entries;
