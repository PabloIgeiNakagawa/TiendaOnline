document.addEventListener('DOMContentLoaded', function () {
    const form = document.getElementById('formComprarTarjeta');
    if (!form) return;

    const radiosMonto = form.querySelectorAll('input[name="MontoTarjetaRegaloId"]');
    const selectCantidad = document.getElementById('Cantidad');
    const resumenCantidad = document.getElementById('resumenCantidad');
    const resumenMonto = document.getElementById('resumenMonto');
    const totalCompra = document.getElementById('totalCompra');

    function formatearMonto(monto) {
        return "$" + Math.max(0, monto).toLocaleString("es-AR", { maximumFractionDigits: 0 });
    }

    function renderTotal() {
        const seleccionado = form.querySelector('input[name="MontoTarjetaRegaloId"]:checked');
        const montoUnitario = seleccionado ? parseFloat(seleccionado.dataset.monto) : 0;
        const cantidad = parseInt(selectCantidad?.value || "1", 10) || 1;

        if (resumenCantidad) resumenCantidad.textContent = cantidad.toString();
        if (resumenMonto) resumenMonto.textContent = montoUnitario > 0 ? formatearMonto(montoUnitario) : "—";
        if (totalCompra) totalCompra.textContent = montoUnitario > 0 ? formatearMonto(montoUnitario * cantidad) : "—";
    }

    radiosMonto.forEach(function (radio) {
        radio.addEventListener('change', renderTotal);
    });
    selectCantidad?.addEventListener('change', renderTotal);

    renderTotal();
});
