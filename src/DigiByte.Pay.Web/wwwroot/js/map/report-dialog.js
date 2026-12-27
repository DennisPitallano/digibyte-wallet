// "Report" on a place's card (specs/048 contracts/ui.md, FR-025). The markup is in MerchantMap.razor. A report says which place, why and
// an optional note; nothing about the visitor is added here.

/** What a visitor reads when a report is refused, by the answer's status. What they typed stays. */
export function problem(status) {
    return status === 404 ? 'This place is no longer on the map, so there is nothing to report.'
        : status === 429 ? "You've sent several reports already. Try again in an hour."
        : status === 400 ? 'Choose a reason, and keep the note to 280 characters.'
        : "Your report couldn't be sent. Check your connection and try again.";
}

/**
 * @param dialog the <dialog> with the form
 * @param send sends { targetId, reason, note }; fails with an error that has a status
 * @param done called after a report was sent
 * @param closed called each time the dialog closes, to put the focus back
 */
export function reportDialog(dialog, { signal, send, done, closed }) {
    const form = dialog.querySelector('form');
    const part = name => dialog.querySelector(`[data-report-${name}]`);
    const [error, submit, note, left, owner] = ['error', 'send', 'note', 'left', 'owner'].map(part);
    let target = null, isStore = true, sending = null;

    const chosen = () => form.querySelector('input[name="reason"]:checked');
    const fail = text => { error.textContent = text; };

    function refresh() {
        left.textContent = `${280 - note.value.length} characters left.`;
        // Only the merchant of a DigiPay store has a dashboard to take it off in.
        owner.hidden = !isStore || chosen()?.value !== 'owner_removal';
    }

    form.addEventListener('input', () => { fail(''); refresh(); }, { signal });
    part('cancel').addEventListener('click', () => dialog.close(), { signal });
    dialog.addEventListener('close', () => {
        sending?.abort();
        sending = null;
        closed();
    }, { signal });

    signal.addEventListener('abort', () => sending?.abort());

    form.addEventListener('submit', async e => {
        e.preventDefault();
        if (sending) return;
        const reason = chosen();
        if (!reason) {
            fail('Choose a reason.');
            form.querySelector('input[name="reason"]').focus();
            return;
        }
        fail('');
        const mine = sending = new AbortController();
        submit.setAttribute('aria-disabled', 'true');
        try {
            await send({ targetId: target, reason: reason.value, note: note.value.trim() || null }, mine.signal);
            if (sending !== mine) return;
            sending = null;
            dialog.close();
            done();
        } catch (e) {
            // Closed in the meantime: there is nobody to tell.
            if (sending !== mine) return;
            sending = null;
            fail(problem(e.status));
        } finally {
            if (!sending) submit.removeAttribute('aria-disabled');
        }
    }, { signal });

    return {
        open(place) {
            [target, isStore] = [place.id, place.kind !== 'place'];
            form.reset();
            fail('');
            refresh();
            part('name').textContent = place.name;
            dialog.showModal();
        },
        close() { if (dialog.open) dialog.close(); },
    };
}
