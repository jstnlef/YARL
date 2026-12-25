# Ranked play glossary

## Playing a song

| Term | Meaning |
| --- | --- |
| Attempt | One play of a song, ending in completion or abandonment. Restarting begins another attempt. |
| Slot | One independently scored position in an attempt. Several singers can share a vocal slot. Two guitarists playing the same part occupy two slots. |
| Chart part | The notes selected from the chart, such as five-fret guitar. Called `instrument` in the API. |
| Gameplay mode | The rules for playing those notes. A keyboard player can use `ProKeys` mode on a five-fret guitar part. |
| Performance | The scoring result of a single slot or the band as a whole. |
| Replay snapshot | A recording saved while the attempt is still in progress. Play can continue after the save. |

## Crediting a score

| Term | Meaning |
| --- | --- |
| Provider | A leaderboard service with its own catalog, accounts and rules. |
| Linked player | A person seeking credit through an account at that provider. A loadout change leaves the account unchanged. |
| Guest | A player whose contribution counts toward the band score without a personal account claim. |
| Lineup | The scoring slots and their selected parts, including duplicates. Used to calculate the Expert reference. |
| Competitor | The owner of a standing. For solo play, one account. For a band, the set of linked accounts and the number of guests. |
| Expert reference | The points earned by bots playing the lineup on Expert. This is the denominator for band rankings. |
| Eligibility | Whether a song or performance meets the provider's competition rules. A readable replay can still be ineligible. |
| Attribution | Which accounts receive credit. Possessing a replay cannot establish who played. |
| Submission | A request for one provider to evaluate a performance. A retry with the original key, bytes, ruleset and ordered account claims belongs to the same submission. |
| Standings snapshot | The set of decisions included when reading the first page. Later pages exclude newer submissions. |
