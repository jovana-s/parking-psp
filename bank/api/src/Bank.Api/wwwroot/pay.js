// Only helps the customer while typing. The bank checks everything again, so the page is safe without this script too.
(() => {
    const form = document.getElementById('card-form');
    const { pan, holder, expiry, cvv } = form.elements;
    const button = form.querySelector('button');
    const digits = (text) => text.replace(/\D/g, '');

    const passesLuhn = (number) =>
        [...number].reverse().reduce((sum, char, i) => {
            const digit = Number(char) * (i % 2 === 1 ? 2 : 1);
            return sum + (digit > 9 ? digit - 9 : digit);
        }, 0) % 10 === 0;

    const brandOf = (number) =>
        /^4/.test(number) ? 'visa'
            : /^(5[1-5]|2[2-7])/.test(number) ? 'mastercard'
                : /^9891/.test(number) ? 'dina'
                    : null;

    const checks = [
        [pan, () => digits(pan.value).length === 16 && passesLuhn(digits(pan.value))],
        [holder, () => holder.value.trim().length >= 2 && !/\d/.test(holder.value)],
        [expiry, () => /^(0[1-9]|1[0-2])\/\d{2}$/.test(expiry.value)],
        [cvv, () => /^\d{3}$/.test(cvv.value)],
    ];

    const show = (input, isCorrect) => {
        input.setAttribute('aria-invalid', String(!isCorrect));
        document.getElementById(`${input.id}-error`).hidden = isCorrect;
        return isCorrect;
    };

    // Rewrites the value only when the cursor is at the end, so that correcting a digit in the middle is not disturbed.
    const format = (input, change) => input.addEventListener('input', () => {
        if (input.selectionStart === input.value.length) {
            input.value = change(input.value);
        }
    });
    format(pan, (value) => digits(value).slice(0, 16).replace(/(\d{4})(?=\d)/g, '$1 '));
    format(expiry, (value) => digits(value).slice(0, 4).replace(/^(\d{2})(?=\d)/, '$1/'));
    format(cvv, (value) => digits(value).slice(0, 3));

    pan.addEventListener('input', () => {
        const brand = brandOf(digits(pan.value));
        document.querySelectorAll('[data-brand]').forEach((logo) =>
            logo.classList.toggle('dimmed', brand !== null && logo.dataset.brand !== brand));
    });

    checks.forEach(([input, isCorrect]) => input.addEventListener('change', () => show(input, isCorrect())));

    form.addEventListener('submit', (event) => {
        const wrong = checks.filter(([input, isCorrect]) => !show(input, isCorrect()));
        if (wrong.length > 0) {
            event.preventDefault();
            wrong[0][0].focus();
            return;
        }
        button.disabled = true; // a double click must not send the form twice
    });
    window.addEventListener('pageshow', () => { button.disabled = false; });

    // At the deadline the page is opened again (with GET) and shows that the time is up.
    setTimeout(() => location.replace(location.pathname), Number(form.dataset.msLeft) + 1000);
})();
