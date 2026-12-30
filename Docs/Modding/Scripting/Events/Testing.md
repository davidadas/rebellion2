# Testing game events

1. In the [event editor](Editor.md), choose **Apply event**. Fix any errors and connect or
   remove loose cards.
2. Choose **File > Save** and **File > Validate**.
3. Open **Test** and choose **Play as** for the faction that should see the result. For the
   [first event](Index.md#adding-an-event), play as the Alliance and check for the message
   on tick 10.
4. Save and reload the campaign. Check that one-time events stay complete and recurring
   events resume on schedule.

For a long delay, temporarily shorten the schedule in your working copy. Restore the intended
values and validate again before sharing.

## If the event does not run

- Check that `GameEventsPath` points to the edited catalog and each event ID is unique.
- Use either a [schedule](Schedules.md) or [triggers](../Triggers.md). Check the tick or
  reproduce the gameplay result that starts the event.
- Check the [binding names](../Bindings.md) against the trigger arguments. A top-level
  `Bind` using `From` needs one matching object. A recurring event skips an empty selection.
- Check whether all [conditions](../Conditionals.md) can pass at the same time. For a repeat
  event, check `MaximumActivations` and the schedule's `Until` conditions.
- Check dependencies for cycles, including actions that trigger each other.

Event IDs and variable keys are saved with the campaign. Start a fresh campaign when testing
changes to them.

---

<p align="center"><a href="Examples.md">← Examples</a> · <a href="Index.md">Event guide</a></p>
