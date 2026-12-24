document.addEventListener('DOMContentLoaded', function () {
    // --- SELECTORES ---
    const radioLocal = document.getElementById('radioLocal');
    const radioEnvio = document.getElementById('radioEnvio');
    const seccionDir = document.getElementById('seccionDireccion');
    const infoRetiro = document.getElementById('infoRetiro');
    const textoEnvio = document.getElementById('textoEnvio');
    const textoTotal = document.getElementById('textoTotal');
    const avisoEnvioGratis = document.getElementById('avisoEnvioGratis');
    const panelResumen = document.querySelector('[data-subtotal]');
    const subtotal = panelResumen ? parseFloat(panelResumen.dataset.subtotal) || 0 : 0;
    const envioGratisDesde = panelResumen ? parseFloat(panelResumen.dataset.envioGratisDesde) || 0 : 0;

    // --- TARJETA DE REGALO (validación en vivo, el server re-valida al crear el pedido) ---
    const inputTarjeta = document.getElementById('CodigoTarjetaRegalo');
    const btnValidarTarjeta = document.getElementById('btnValidarTarjetaRegalo');
    const mensajeTarjeta = document.getElementById('mensajeTarjetaRegalo');
    const filaTarjeta = document.getElementById('filaTarjetaRegalo');
    const textoTarjeta = document.getElementById('textoTarjetaRegalo');
    let envioActual = null; // null = envío sin cotizar
    let tarjetaAplicada = { valida: false, montoAplicable: 0 };
    let cotizacionEnCurso = null; // AbortController de la cotización en vuelo
    let validacionTarjetaEnCurso = null; // AbortController de la validación en vuelo

    const btnContinuar = document.getElementById('btnContinuarAlPago');
    const btnConfirmar = document.getElementById('btnConfirmarCompra');

    const selectDireccionGuardada = document.getElementById('DireccionSeleccionadaId');
    const bloqueNuevaDireccion = document.getElementById('bloqueNuevaDireccion');

    const $provincia = document.getElementById("selectProvincia");
    const $localidad = document.getElementById("selectLocalidad");
    const $codigoPostal = document.querySelector('input[name="NuevaDireccion.CodigoPostal"]');
    const $calle = document.querySelector('input[name="NuevaDireccion.Calle"]');

    // --- 1. VALIDACIÓN DE LA ENTREGA (habilita "Continuar al pago" y el submit) ---
    function entregaCompleta() {
        // Caso A: Retiro en local
        if (radioLocal && radioLocal.checked) return true;

        // Caso B: Envío a domicilio: una guardada O la nueva completa
        if (radioEnvio && radioEnvio.checked) {
            const selectGuardada = document.getElementById('DireccionSeleccionadaId');
            const tieneGuardada = selectGuardada && selectGuardada.value !== "";

            const inputCalle = document.querySelector('input[name="NuevaDireccion.Calle"]');
            const inputNumero = document.querySelector('input[name="NuevaDireccion.Numero"]');
            const inputEtiqueta = document.querySelector('input[name="NuevaDireccion.Etiqueta"]');
            const inputCP = document.querySelector('input[name="NuevaDireccion.CodigoPostal"]');
            const selectProv = document.getElementById("selectProvincia");
            const selectLoc = document.getElementById("selectLocalidad");

            const tieneNuevaCompleta =
                inputCalle && inputCalle.value.trim().length >= 3 &&
                inputNumero && inputNumero.value.trim() !== "" &&
                inputEtiqueta && inputEtiqueta.value.trim() !== "" &&
                inputCP && inputCP.value.trim().length >= 4 && // CP en Argentina tiene min 4
                selectProv && selectProv.value !== "" &&
                selectLoc && selectLoc.value !== "";

            return tieneGuardada || tieneNuevaCompleta;
        }

        return false;
    }

    function validarEstadoBotones() {
        if (btnContinuar) btnContinuar.disabled = !entregaCompleta();
        if (btnConfirmar) btnConfirmar.disabled = !entregaCompleta();
    }

    // --- 2. TOTAL Y ENVÍO EN VIVO ---
    function formatearMonto(monto) {
        return "$" + Math.max(0, monto).toLocaleString("es-AR", { maximumFractionDigits: 0 });
    }

    function mostrarAvisoEnvioGratis(texto, esGratis) {
        if (!avisoEnvioGratis) return;
        avisoEnvioGratis.textContent = texto;
        avisoEnvioGratis.className = "small mt-1 fw-semibold " + (esGratis ? "text-success" : "text-muted");
    }

    function ocultarAvisoEnvioGratis() {
        if (!avisoEnvioGratis) return;
        avisoEnvioGratis.textContent = "";
        avisoEnvioGratis.className = "small mt-1 fw-semibold d-none";
    }

    // Hint mientras el envío a domicilio todavía no tiene provincia (el costo lo cotiza el server).
    function mostrarAvisoEnvioGratisSinProvincia() {
        if (envioGratisDesde <= 0) {
            ocultarAvisoEnvioGratis();
            return;
        }
        if (subtotal >= envioGratisDesde) {
            mostrarAvisoEnvioGratis("Tu compra tiene envío gratis.", true);
        } else {
            mostrarAvisoEnvioGratis(`Envío gratis en compras desde ${formatearMonto(envioGratisDesde)}.`, false);
        }
    }

    function renderTotal() {
        if (!textoTotal) return;
        if (envioActual === null) {
            textoTotal.innerText = "—"; // envío sin cotizar: no inventamos el total
            return;
        }
        const base = subtotal + envioActual;
        const descuento = tarjetaAplicada.valida
            ? Math.min(tarjetaAplicada.montoAplicable, base)
            : 0;
        textoTotal.innerText = formatearMonto(base - descuento);
    }

    function setTotal(costoEnvio) {
        const envioAnterior = envioActual;
        envioActual = costoEnvio;
        renderTotal();

        // Si el envío cambió con una tarjeta ya aplicada, el monto aplicable
        // depende del nuevo total: se re-valida (el server siempre recalcula).
        if (inputTarjeta?.value.trim() && tarjetaAplicada.valida && envioAnterior !== costoEnvio) {
            validarTarjetaRegalo();
        }
    }

    function mostrarMensajeTarjeta(texto, esError) {
        if (!mensajeTarjeta) return;
        mensajeTarjeta.textContent = texto || "";
        mensajeTarjeta.className = "form-text " + (esError ? "text-danger" : "text-success");
    }

    function limpiarTarjetaAplicada() {
        tarjetaAplicada = { valida: false, montoAplicable: 0 };
        filaTarjeta?.classList.add('d-none');
        renderTotal();
    }

    function cancelarValidacionTarjeta() {
        if (validacionTarjetaEnCurso) {
            validacionTarjetaEnCurso.abort();
            validacionTarjetaEnCurso = null;
        }
    }

    async function validarTarjetaRegalo() {
        const codigo = inputTarjeta?.value.trim() ?? "";
        if (!codigo) {
            cancelarValidacionTarjeta();
            limpiarTarjetaAplicada();
            mostrarMensajeTarjeta("", false);
            return;
        }

        cancelarValidacionTarjeta();
        const controller = new AbortController();
        validacionTarjetaEnCurso = controller;

        const totalDisplay = subtotal + (envioActual ?? 0);
        try {
            const response = await fetch(
                `/Checkout/ValidarTarjetaRegalo?codigo=${encodeURIComponent(codigo)}&total=${encodeURIComponent(totalDisplay)}`,
                { signal: controller.signal });
            if (!response.ok) throw new Error("Error en servidor");

            const data = await response.json();
            if (validacionTarjetaEnCurso !== controller) return;
            validacionTarjetaEnCurso = null;
            if (data.valida && data.montoAplicable > 0) {
                tarjetaAplicada = { valida: true, montoAplicable: data.montoAplicable };
                if (filaTarjeta && textoTarjeta) {
                    textoTarjeta.textContent = "-" + formatearMonto(data.montoAplicable);
                    filaTarjeta.classList.remove('d-none');
                }
                const base = subtotal + (envioActual ?? 0);
                const cubreTodo = data.montoAplicable >= base;
                mostrarMensajeTarjeta(
                    cubreTodo
                        ? `Tu tarjeta cubre todo el pedido. Saldo disponible: ${formatearMonto(data.saldo)}.`
                        : `Se aplicarán ${formatearMonto(data.montoAplicable)}. Saldo disponible: ${formatearMonto(data.saldo)}.`,
                    false);
            } else {
                limpiarTarjetaAplicada();
                mostrarMensajeTarjeta(data.mensaje || "La tarjeta no está disponible.", true);
            }
        } catch (error) {
            if (error.name === "AbortError") return;
            if (validacionTarjetaEnCurso !== controller) return;
            validacionTarjetaEnCurso = null;
            console.error("Error al validar tarjeta de regalo:", error);
            limpiarTarjetaAplicada();
            mostrarMensajeTarjeta("No pudimos validar la tarjeta. Intentá de nuevo.", true);
        }
        renderTotal();
    }

    // --- 3. INTERFAZ (MOSTRAR/OCULTAR) ---
    function actualizarInterfaz() {
        if (radioEnvio && radioEnvio.checked) {
            seccionDir.classList.remove('d-none');
            infoRetiro?.classList.add('d-none');

            // El costo lo cotiza el server contra la tabla de zonas: en vivo según la provincia.
            const guardadaSeleccionada = selectDireccionGuardada?.selectedOptions[0];
            if (guardadaSeleccionada?.dataset.provincia) {
                cotizarEnvio(guardadaSeleccionada.dataset.provincia);
            } else {
                textoEnvio.innerText = "Elegí una provincia";
                setTotal(null);
                mostrarAvisoEnvioGratisSinProvincia();
            }

            if ($provincia && $provincia.options.length <= 1) {
                cargarProvincias();
            }
        } else if (radioLocal && radioLocal.checked) {
            cancelarCotizacionEnvio();
            seccionDir.classList.add('d-none');
            infoRetiro?.classList.remove('d-none');
            textoEnvio.innerText = "Sin costo";
            ocultarAvisoEnvioGratis();
            setTotal(0);
        } else {
            // Sin entrega elegida todavía
            cancelarCotizacionEnvio();
            seccionDir.classList.add('d-none');
            infoRetiro?.classList.add('d-none');
            textoEnvio.innerText = "A calcular";
            ocultarAvisoEnvioGratis();
            setTotal(null);
        }
        validarEstadoBotones();
    }

    // --- 3b. COTIZACIÓN EN VIVO (el precio real lo fija igual el server al finalizar) ---
    function cancelarCotizacionEnvio() {
        if (cotizacionEnCurso) {
            cotizacionEnCurso.abort();
            cotizacionEnCurso = null;
        }
    }

    async function cotizarEnvio(provincia) {
        if (!textoEnvio) return;
        // Una respuesta lenta de la provincia anterior no puede pisar la actual:
        // se aborta la cotización en vuelo y se descarta si llega tarde igual.
        cancelarCotizacionEnvio();
        const controller = new AbortController();
        cotizacionEnCurso = controller;

        textoEnvio.innerText = "Calculando...";
        try {
            const response = await fetch(
                `/Checkout/CotizarEnvio?provincia=${encodeURIComponent(provincia)}&subtotal=${encodeURIComponent(subtotal)}`,
                { signal: controller.signal });
            if (!response.ok) throw new Error("Error en servidor");

            const data = await response.json();
            if (cotizacionEnCurso !== controller) return;
            cotizacionEnCurso = null;
            if (data.permitida) {
                textoEnvio.innerText = data.costo === 0 ? "Gratis" : formatearMonto(data.costo);
                setTotal(data.costo);

                if (data.envioGratis) {
                    mostrarAvisoEnvioGratis("¡Envío gratis aplicado!", true);
                } else if (data.envioGratisDesde > 0 && subtotal < data.envioGratisDesde) {
                    const faltante = Math.ceil(data.envioGratisDesde - subtotal);
                    mostrarAvisoEnvioGratis(`Te faltan ${formatearMonto(faltante)} para tener envío gratis.`, false);
                } else {
                    ocultarAvisoEnvioGratis();
                }
            } else {
                textoEnvio.innerText = "No llegamos a esta zona"; // Zona deshabilitada en el panel de envíos
                ocultarAvisoEnvioGratis();
                setTotal(null);
            }
        } catch (error) {
            if (error.name === "AbortError") return;
            if (cotizacionEnCurso !== controller) return;
            cotizacionEnCurso = null;
            console.error("Error al cotizar envío:", error);
            textoEnvio.innerText = "A calcular";
            ocultarAvisoEnvioGratis();
            setTotal(null);
        }
    }

    // --- 4. DIRECCIÓN GUARDADA ---
    if (selectDireccionGuardada) {
        selectDireccionGuardada.addEventListener('change', function () {
            if (this.value !== "") {
                bloqueNuevaDireccion.classList.add('d-none');
                limpiarCamposNuevaDireccion();
                if (radioEnvio && radioEnvio.checked) {
                    cotizarEnvio(this.selectedOptions[0]?.dataset.provincia ?? "");
                }
            } else {
                bloqueNuevaDireccion.classList.remove('d-none');
                if (radioEnvio && radioEnvio.checked) {
                    cancelarCotizacionEnvio();
                    textoEnvio.innerText = "Elegí una provincia";
                    setTotal(null);
                    mostrarAvisoEnvioGratisSinProvincia();
                }
            }
            validarEstadoBotones();
        });
    }

    function limpiarCamposNuevaDireccion() {
        bloqueNuevaDireccion.querySelectorAll('input, select').forEach(el => el.value = "");
        $localidad.disabled = true;
        $localidad.innerHTML = '<option value="">Primero elija una provincia...</option>';
    }

    // --- 5. API GEO ---
    async function cargarProvincias() {
        try {
            const response = await fetch("/api/GeoApi/provincias");
            if (!response.ok) throw new Error("Error en servidor");

            const provincias = await response.json();
            provincias.forEach(p => {
                $provincia.add(new Option(p.nombre, p.nombre));
            });
        } catch (error) {
            console.error("Error al cargar provincias:", error);
            $provincia.innerHTML = '<option value="">Error al cargar provincias</option>';
        }
    }

    if ($provincia) {
        $provincia.addEventListener("change", async function () {
            const valorElegido = this.value;
            if (!$localidad) return;

            if (radioEnvio && radioEnvio.checked) {
                if (valorElegido) {
                    cotizarEnvio(valorElegido);
                } else {
                    cancelarCotizacionEnvio();
                    textoEnvio.innerText = "Elegí una provincia";
                    setTotal(null);
                    mostrarAvisoEnvioGratisSinProvincia();
                }
            }

            $localidad.innerHTML = '<option value="">Cargando localidades...</option>';
            $localidad.disabled = true;
            if ($codigoPostal) $codigoPostal.value = "";

            if (valorElegido) {
                try {
                    const response = await fetch(`/api/GeoApi/localidades?provincia=${encodeURIComponent(valorElegido)}`);
                    if (!response.ok) throw new Error("Error en servidor");

                    const localidades = await response.json();

                    $localidad.innerHTML = '<option value="">Seleccione una localidad...</option>';
                    localidades.forEach(l => {
                        $localidad.add(new Option(l.nombre, l.nombre));
                    });
                    $localidad.disabled = false;
                } catch (error) {
                    console.error("Error al cargar localidades:", error);
                    $localidad.innerHTML = '<option value="">Error al cargar</option>';
                }
            }
            validarEstadoBotones();
        });
    }

    // --- 6. EVENTOS Y ARRANQUE ---
    if (radioLocal && radioEnvio) {
        radioLocal.addEventListener('change', actualizarInterfaz);
        radioEnvio.addEventListener('change', actualizarInterfaz);
    }

    // Los cambios de pago solo revalidan el submit (MP viene pre-seleccionado).
    document.querySelectorAll('input[name="MetodoPagoId"]').forEach(function (radio) {
        radio.addEventListener('change', validarEstadoBotones);
    });

    // Tarjeta de regalo: validar con el botón, al salir del campo o con Enter.
    if (btnValidarTarjeta && inputTarjeta) {
        btnValidarTarjeta.addEventListener('click', validarTarjetaRegalo);
        inputTarjeta.addEventListener('blur', function () {
            if (this.value.trim() && !tarjetaAplicada.valida) validarTarjetaRegalo();
        });
        inputTarjeta.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                e.preventDefault();
                validarTarjetaRegalo();
            }
        });
        inputTarjeta.addEventListener('input', function () {
            cancelarValidacionTarjeta();
            if (tarjetaAplicada.valida) limpiarTarjetaAplicada();
            if (!this.value.trim()) mostrarMensajeTarjeta("", false);
        });
    }

    document.querySelector('input[name="NuevaDireccion.Etiqueta"]')?.addEventListener('input', validarEstadoBotones);
    document.querySelector('input[name="NuevaDireccion.CodigoPostal"]')?.addEventListener('input', validarEstadoBotones);
    document.querySelector('input[name="NuevaDireccion.Calle"]')?.addEventListener('input', validarEstadoBotones);
    document.querySelector('input[name="NuevaDireccion.Numero"]')?.addEventListener('input', validarEstadoBotones);

    // Un click = un pedido: al enviar, el botón se apaga y no dispara otra vez.
    // El POST no tiene idempotencia; sin esto un doble click crea dos pedidos.
    const formFinalizar = document.getElementById('formFinalizarCompra');
    formFinalizar?.addEventListener('submit', function (e) {
        // La validación cliente canceló el submit: no apagar el botón.
        if (e.defaultPrevented) return;

        if (btnConfirmar) {
            btnConfirmar.disabled = true;
            btnConfirmar.textContent = 'Procesando...';
        }
    });

    // Ejecutar al cargar la página
    actualizarInterfaz();
    if (inputTarjeta?.value.trim()) validarTarjetaRegalo();
});
