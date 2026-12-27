// Vista grilla/lista del catálogo y chevrons de las categorías plegables.
(function () {
    var container = document.getElementById('productosContainer');
    var btnGrid = document.getElementById('btnGrid');
    var btnList = document.getElementById('btnList');

    function aplicarVista(vista) {
        if (!container) return;
        var esLista = vista === 'list';

        container.classList.toggle('row-cols-md-2', !esLista);
        container.classList.toggle('row-cols-lg-3', !esLista);
        container.classList.toggle('row-cols-1', esLista);

        // En lista la card pasa a horizontal: la imagen queda como miniatura
        // a la izquierda y la info ocupa el resto del ancho.
        container.querySelectorAll('[data-producto-card]').forEach(function (card) {
            card.classList.toggle('flex-row', esLista);
        });
        container.querySelectorAll('[data-producto-imagen]').forEach(function (imagen) {
            imagen.classList.toggle('w-25', esLista);
            imagen.classList.toggle('flex-shrink-0', esLista);
            imagen.classList.toggle('d-flex', esLista);
            imagen.classList.toggle('align-items-center', esLista);
        });
        // En lista la card es ancha: el botón no necesita ocupar todo el ancho.
        container.querySelectorAll('[data-accion-card]').forEach(function (boton) {
            boton.classList.toggle('w-100', !esLista);
        });

        if (btnGrid) {
            btnGrid.classList.toggle('active', !esLista);
            btnGrid.setAttribute('aria-pressed', String(!esLista));
        }
        if (btnList) {
            btnList.classList.toggle('active', esLista);
            btnList.setAttribute('aria-pressed', String(esLista));
        }
    }

    btnGrid?.addEventListener('click', function () { aplicarVista('grid'); });
    btnList?.addEventListener('click', function () { aplicarVista('list'); });
})();

// Las categorías con subcategorías se pliegan con el collapse de Bootstrap:
// el ícono acompaña al estado real del panel (show/hide), no al click.
document.querySelectorAll('[data-bs-toggle="collapse"]').forEach(function (boton) {
    var selector = boton.getAttribute('data-bs-target');
    var panel = selector ? document.querySelector(selector) : null;
    var icono = boton.querySelector('i');
    if (!panel || !icono) return;

    panel.addEventListener('show.bs.collapse', function () {
        icono.classList.replace('bi-chevron-right', 'bi-chevron-down');
    });
    panel.addEventListener('hide.bs.collapse', function () {
        icono.classList.replace('bi-chevron-down', 'bi-chevron-right');
    });
});
