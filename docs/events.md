# Каталог інтеграційних подій

Контракти — у `src/Shared/FootballClub.IntegrationEvents`. Обмін RabbitMQ: topic `fc.events`, routing key = тип події. Повний перелік — розд. 10 ТЗ.

| Тип | Продюсер | Споживачі | Статус |
|---|---|---|---|
| `core.test.ping` | Core | Analytics | реалізовано (M0, перевірка ланцюга) |
| `core.match.scheduled` | Core (Team) | Ticketing, Analytics | реалізовано (M1.3): створення матчу |
| `core.match.rescheduled` | Core (Team) | Ticketing, Analytics | реалізовано (M1.3): зміна `kickoffAt` через PATCH |
| `core.match.postponed` | Core (Team) | Ticketing, Analytics | реалізовано (M1.3): `newKickoffAt` може бути `null` |
| `core.match.suspended` / `core.match.resumed` | Core (Team) | Ticketing | реалізовано (M1.3) |
| `core.match.cancelled` | Core (Team) | Ticketing, Analytics | реалізовано (M1.3) |
| `core.match.played` | Core (Team) | Analytics | реалізовано (M1.3): внесення результату |
| `core.player.registered` | Core (Team) | Analytics | реалізовано (M1.3): публікується при першій активації (`PendingRegistration → Active`) |
| `core.player.archived` | Core (Team) | Analytics | реалізовано (M1.3) |
| `core.clearance.changed` | Core (Medical) | Analytics | реалізовано (M2.3): `playerId`, `teamId`, `status`, `expectedReturnDate`; **без діагнозу** (NFR-06). Публікується при кожній зміні допуску в транзакції зміни |
| `ticketing.ticket.sold` | Ticketing | Core (Finance), Analytics | реалізовано (M5.2): `orderId`, `ticketIds`, `saleEventId`, `matchId`, `sectorCodes`, `amount`; публікується в транзакції оплати |
| `ticketing.ticket.refunded` | Ticketing | Core (Finance), Analytics | реалізовано (M5.2/M5.4): `orderId`, `ticketIds`, `amount` |
| `ticketing.notification.requested` | Ticketing | Ticketing.Notifier (той самий сервіс) | реалізовано (M5.2): `channel` (`email`/`sms`), `templateKey` (`ticket.purchased`, `ticket.postponed.decision`, `ticket.refunded`, `ticket.cancelled.refund`), `recipients`, `data` |
| `ticketing.seasonticket.sold` | Ticketing | Analytics | реалізовано (M5.3): `seasonTicketId`, `productId`, `amount` |
| `ticketing.entry.scanned` | Ticketing | Analytics (відвідуваність; бали нараховує сам Ticketing) | реалізовано (M5.5): `matchId`, `sectorCode`, `scannedAt` |
| `ticketing.membership.changed` | Ticketing | Analytics | реалізовано (M6.1): `fanId` (непрозорий), `tier` (`Member`/`Silver`/`Gold`/`null`), `isActive` |
| `core.contract.accrued` | Core (Finance) | Analytics | реалізовано (M6.2): `contractId`, `partyType`, `partyId`, `period` (перший день місяця), `amount`, `currency` |

Події записуються в `messaging.outbox_messages` у тій самій транзакції, що й зміна даних (модулі Core мають право лише `INSERT` на цю таблицю, ADR-0007). Споживачі: Ticketing (`core.match.*`), Core.Finance (`ticketing.*sold/refunded`), Analytics (усі проєкції M6.3, обробники ідемпотентні).
