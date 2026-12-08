document.querySelectorAll(".btn-copiar").forEach(function (btn) {
    btn.addEventListener("click", function () {
        navigator.clipboard.writeText(btn.dataset.valor).then(function () {
            const icono = btn.querySelector("i");
            icono.classList.replace("bi-clipboard", "bi-clipboard-check");
            setTimeout(function () { icono.classList.replace("bi-clipboard-check", "bi-clipboard"); }, 1500);
        });
    });
});
