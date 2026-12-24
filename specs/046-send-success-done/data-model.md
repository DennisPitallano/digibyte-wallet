# Data Model: Keep the "Sent" Card Open Until Done

No stored data and no new entities.

The only state is `sentTxId` on the Send page: unset means no card; set means the card is shown. It is cleared by leaving the page (Done, stay in wallet, return to site, lock, Back or reload).
