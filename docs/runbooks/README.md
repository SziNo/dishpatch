# Runbooks

One for each alert in [`apps/alerts/rules.yaml`](../../apps/alerts/rules.yaml), with the same name. They say what the alert means, what to look at, and what to do.

**First, for every alert:** what else is firing, and what changed last? One cause usually raises several alerts. The one nearest to the cause
is often not the loudest.

| Alert                                                 | In one sentence                                                                           |
| ----------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| [ApiErrorRateHigh](ApiErrorRateHigh.md)               | More than 5% of the requests to one route end with a 5xx.                                 |
| [ApiLatencyHigh](ApiLatencyHigh.md)                   | The p95 of one route is above one second.                                                 |
| [CacheHitRateLow](CacheHitRateLow.md)                 | Less than half of the menus come from Valkey.                                             |
| [CpuHigh](CpuHigh.md)                                 | A process uses more than one processor.                                                   |
| [DatabasePoolExhausted](DatabasePoolExhausted.md)     | Almost every connection of one process is in use.                                         |
| [DeadLettersPresent](DeadLettersPresent.md)           | Messages were given up after five tries.                                                  |
| [DeliveriesFallingBehind](DeliveriesFallingBehind.md) | Less than half as many orders are delivered as were paid.                                 |
| [LiveConnectionsUnstable](LiveConnectionsUnstable.md) | The live connections of the browsers end after less than half a minute.                   |
| [MemoryHigh](MemoryHigh.md)                           | A process uses more than 400 MB.                                                          |
| [MessagesFailing](MessagesFailing.md)                 | More than 5% of the tries to handle a message fail.                                       |
| [OrdersNotPaid](OrdersNotPaid.md)                     | More than 20% of the new orders end as `payment_failed`.                                  |
| [OrdersStartLate](OrdersStartLate.md)                 | Customers have paid, and the kitchen begins late.                                         |
| [OutboxNotDraining](OutboxNotDraining.md)             | A service wrote a message to its outbox and cannot send it.                               |
| [PaymentCallsFailing](PaymentCallsFailing.md)         | More than 10% of the calls to the payment provider fail or time out.                      |
| [PaymentCircuitOpen](PaymentCircuitOpen.md)           | Too many payments failed, so the API does not call the provider for 15 seconds at a time. |
| [PaymentSlow](PaymentSlow.md)                         | A customer waits more than two seconds for the payment.                                   |
| [ProcessRestarted](ProcessRestarted.md)               | A process has started again within the last five minutes.                                 |
| [QueueBacklog](QueueBacklog.md)                       | More than 15 messages of a queue are waiting, or were taken and not finished.             |
| [QueueMessagesOld](QueueMessagesOld.md)               | A message waits for more than 15 seconds before somebody takes it.                        |
| [QueueReaderPaused](QueueReaderPaused.md)             | A process is not ready, so it takes no messages.                                          |
| [ServiceDown](ServiceDown.md)                         | Prometheus cannot read the metrics of a process.                                          |
| [ThreadPoolSaturated](ThreadPoolSaturated.md)         | Work waits for a thread.                                                                  |
