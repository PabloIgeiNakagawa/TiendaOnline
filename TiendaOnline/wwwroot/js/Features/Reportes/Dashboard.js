// Guard: si Chart.js no llegó (archivo ausente, bloqueo de red), TODO el
// dashboard moría en silencio con un TypeError en su primera línea. El banner
// #graficos-averia avisa y corta acá: las tablas son HTML rendereado por Razor
// y se pintan igual, solo faltan los gráficos.
if (typeof Chart === "undefined") {
    const averia = document.getElementById("graficos-averia");
    if (averia) averia.classList.remove("d-none");
} else {
    // Paleta y tipografía leen el tema vigente al cargar (site.js aplica el
    // tema guardado en el <head>, antes de este script): los gráficos no
    // quedan con texto gris oscuro sobre fondo negro.
    const esTemaOscuro = document.documentElement.getAttribute("data-bs-theme") === "dark";
    const colorTexto = esTemaOscuro ? "#b6b1c9" : "#6c757d";
    const colorGrilla = esTemaOscuro ? "rgba(255, 255, 255, 0.08)" : "rgba(0, 0, 0, 0.06)";
    const fondoTarjeta = esTemaOscuro ? "#1f1c2b" : "#f8f9fa";

    Chart.defaults.font.family = '-apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif';
    Chart.defaults.color = colorTexto;
    Chart.defaults.borderColor = colorGrilla;

    const tooltipBase = {
        backgroundColor: "rgba(0, 0, 0, 0.85)",
        padding: 10,
        cornerRadius: 6
    };

    const formatearPesos = (valor) => "$" + Number(valor || 0).toLocaleString("es-AR", {
        minimumFractionDigits: 0,
        maximumFractionDigits: 0
    });

    // Los datos de cada gráfico viajan como <script type="application/json">
    // junto a su canvas (los arma Razor en el parcial de cada sección). Si el
    // contenedor no llegó (sección caída), no hay tag ni canvas: no se arma nada.
    const leerDatos = (id) => {
        const tag = document.getElementById(id);
        try {
            return tag ? JSON.parse(tag.textContent) : [];
        } catch {
            return [];
        }
    };

    const hayDatos = (datos) => Array.isArray(datos) && datos.length > 0;

    const armarVentasMensuales = () => {
        const canvas = document.getElementById("graficoVentasMensuales");
        if (!canvas || Chart.getChart(canvas)) return;

        const datos = leerDatos("datosVentas");
        if (!hayDatos(datos)) return;

        new Chart(canvas, {
            type: "line",
            data: {
                labels: datos.map(v => v.nombreMes),
                datasets: [{
                    label: "Ventas",
                    data: datos.map(v => v.totalVentas),
                    borderColor: "#7c3aed",
                    backgroundColor: "rgba(124, 58, 237, 0.12)",
                    borderWidth: 2,
                    fill: true,
                    tension: 0.35,
                    pointRadius: 3,
                    pointHoverRadius: 5,
                    pointBackgroundColor: "#7c3aed",
                    pointBorderColor: fondoTarjeta,
                    pointBorderWidth: 2
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: true,
                interaction: {
                    mode: "index",
                    intersect: false
                },
                plugins: {
                    legend: {
                        display: false
                    },
                    tooltip: {
                        ...tooltipBase,
                        callbacks: {
                            label: function (context) {
                                return " Ventas: " + formatearPesos(context.parsed.y);
                            }
                        }
                    }
                },
                scales: {
                    y: {
                        beginAtZero: true,
                        ticks: {
                            callback: function (value) {
                                return formatearPesos(value);
                            }
                        },
                        grid: {
                            color: colorGrilla
                        }
                    },
                    x: {
                        grid: {
                            display: false
                        }
                    }
                }
            }
        });
    };

    const armarEstadosPedidos = () => {
        const canvas = document.getElementById("graficoEstadosPedidos");
        if (!canvas || Chart.getChart(canvas)) return;

        const datos = leerDatos("datosEstados");
        if (!datos || Array.isArray(datos)) return;

        new Chart(canvas, {
            type: "doughnut",
            data: {
                labels: ["Nuevos", "En preparación", "Enviados", "Entregados", "Cancelados"],
                datasets: [{
                    data: [
                        datos.totalNuevos || 0,
                        datos.totalEnPreparacion || 0,
                        datos.totalEnviados || 0,
                        datos.totalEntregados || 0,
                        datos.totalCancelados || 0
                    ],
                    backgroundColor: [
                        "#6c757d",      // Nuevo (secondary)
                        "#0dcaf0",      // En Preparación (info)
                        "#7c3aed",      // Enviado (primary)
                        "#198754",      // Entregado (success)
                        "#dc3545"       // Cancelado (danger)
                    ],
                    borderWidth: 2,
                    borderColor: fondoTarjeta
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: true,
                cutout: "60%",
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            padding: 12,
                            usePointStyle: true,
                            boxWidth: 8,
                            font: {
                                size: 12
                            }
                        }
                    },
                    tooltip: {
                        ...tooltipBase,
                        callbacks: {
                            label: function (context) {
                                const label = context.label || "";
                                const value = context.parsed || 0;
                                // Sin pedidos, value/total = NaN% en el tooltip: si
                                // el total es 0, el porcentaje es 0.
                                const total = context.dataset.data.reduce((a, b) => a + b, 0);
                                const percentage = total > 0 ? ((value / total) * 100).toFixed(1) : "0.0";
                                return label + ": " + value + " (" + percentage + "%)";
                            }
                        }
                    }
                }
            }
        });
    };

    const armarMetodoPago = () => {
        const canvas = document.getElementById("graficoMetodoPago");
        if (!canvas || Chart.getChart(canvas)) return;

        const datos = leerDatos("datosMetodoPago");
        if (!hayDatos(datos)) return;

        new Chart(canvas, {
            type: "bar",
            data: {
                labels: datos.map(m => m.metodoDePago),
                datasets: [{
                    label: "Ventas",
                    data: datos.map(m => m.totalVentas),
                    backgroundColor: "#7c3aed",
                    borderWidth: 0,
                    borderRadius: 4,
                    maxBarThickness: 32
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: true,
                indexAxis: "y",
                plugins: {
                    legend: {
                        display: false
                    },
                    tooltip: {
                        ...tooltipBase,
                        callbacks: {
                            label: function (context) {
                                return " Ventas: " + formatearPesos(context.parsed.x);
                            },
                            afterLabel: function (context) {
                                const item = datos[context.dataIndex];
                                return " Pedidos: " + item.cantidadPedidos + " (" + item.porcentajeDelTotal + "%)";
                            }
                        }
                    }
                },
                scales: {
                    x: {
                        beginAtZero: true,
                        ticks: {
                            callback: function (value) {
                                return formatearPesos(value);
                            }
                        },
                        grid: {
                            color: colorGrilla
                        }
                    },
                    y: {
                        grid: {
                            display: false
                        }
                    }
                }
            }
        });
    };

    const armarDiaHora = () => {
        const canvas = document.getElementById("graficoDiaHora");
        if (!canvas || Chart.getChart(canvas)) return;

        const datos = leerDatos("datosDiaHora");
        if (!hayDatos(datos)) return;

        const diasOrdenados = [...datos].sort((a, b) => a.ordenDia - b.ordenDia);
        new Chart(canvas, {
            type: "bar",
            data: {
                labels: diasOrdenados.map(d => d.diaSemana),
                datasets: [
                    {
                        label: "Madrugada (00-06)",
                        data: diasOrdenados.map(d => d.madrugada),
                        backgroundColor: "#4c1d95",
                        borderRadius: 3
                    },
                    {
                        label: "Mañana (06-12)",
                        data: diasOrdenados.map(d => d.manana),
                        backgroundColor: "#7c3aed",
                        borderRadius: 3
                    },
                    {
                        label: "Tarde (12-18)",
                        data: diasOrdenados.map(d => d.tarde),
                        backgroundColor: "#a78bfa",
                        borderRadius: 3
                    },
                    {
                        label: "Noche (18-00)",
                        data: diasOrdenados.map(d => d.noche),
                        backgroundColor: "#c4b5fd",
                        borderRadius: 3
                    }
                ]
            },
            options: {
                responsive: true,
                maintainAspectRatio: true,
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            padding: 12,
                            usePointStyle: true,
                            boxWidth: 8,
                            font: { size: 12 }
                        }
                    },
                    tooltip: {
                        ...tooltipBase,
                        callbacks: {
                            label: function (context) {
                                return " " + context.dataset.label + ": " + context.parsed.y + " pedidos";
                            }
                        }
                    }
                },
                scales: {
                    x: {
                        stacked: true,
                        grid: { display: false }
                    },
                    y: {
                        stacked: true,
                        beginAtZero: true,
                        ticks: {
                            precision: 0
                        },
                        grid: {
                            color: colorGrilla
                        }
                    }
                }
            }
        });
    };

    // ARMADO POR PINTADO: el caparazón reparte el HTML por data-seccion (site.js)
    // y cada pintado dispara el armado de los gráficos que llegaron en ese
    // reparto. El guard Chart.getChart evita duplicados si un contenedor se
    // repinta (Reintentar): un canvas nuevo nunca tiene gráfico armado.
    const armarGraficos = () => {
        armarVentasMensuales();
        armarEstadosPedidos();
        armarMetodoPago();
        armarDiaHora();
    };

    document.addEventListener("fragmento:pintado", armarGraficos);
    // Cinturón y tirantes: si el reparto corrió antes de este script, el
    // pintado ya pasó — el armado directo lo recupera.
    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", armarGraficos);
    } else {
        armarGraficos();
    }
}

// Relojito vivo: #ultimaActualizacion vive en el header estático del caparazón.
setInterval(() => {
    const reloj = document.getElementById("ultimaActualizacion");
    if (!reloj) return;
    const fecha = new Date();
    const opciones = {
        day: "2-digit",
        month: "2-digit",
        year: "numeric",
        hour: "2-digit",
        minute: "2-digit"
    };
    reloj.textContent = fecha.toLocaleString("es-AR", opciones);
}, 60000);

// Imprimir: los estilos @media print del dashboard ocultan botones y menús;
// el diálogo del navegador permite guardar el reporte como PDF.
document.getElementById("btnImprimir")?.addEventListener("click", () => window.print());
