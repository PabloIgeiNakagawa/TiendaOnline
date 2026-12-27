document.addEventListener('DOMContentLoaded', function () {

    document.addEventListener('click', function (e) {

        const btn = e.target.closest('.password-toggle');
        if (!btn) return;

        const input = document.getElementById(btn.dataset.target);
        const icon = btn.querySelector('.password-icon');
        if (!input || !icon) return;

        const mostrar = input.type === 'password';

        input.type = mostrar ? 'text' : 'password';
        icon.className = mostrar
            ? 'bi bi-eye-slash password-icon'
            : 'bi bi-eye password-icon';
        btn.setAttribute('aria-label', mostrar ? 'Ocultar contraseña' : 'Mostrar contraseña');
        btn.setAttribute('aria-pressed', mostrar ? 'true' : 'false');
    });

});
