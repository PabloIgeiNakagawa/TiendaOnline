import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  AsientoDetalle,
  AsientoResumen,
  Balance,
  FormatoCsv,
  RegistrarArqueo,
  ResultadoArqueo,
  ResultadoConciliacion,
  ResultadoImportacion,
  ResumenConciliacion,
} from './modelos';

/**
 * Cliente tipado de la API del backoffice. La sesión viaja en la cookie
 * HttpOnly que abre el SSO de la tienda: acá no se maneja ningún token.
 */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);

  asientos(desde?: string, hasta?: string): Observable<AsientoResumen[]> {
    let params = new HttpParams();
    if (desde) params = params.set('desde', desde);
    if (hasta) params = params.set('hasta', hasta);
    return this.http.get<AsientoResumen[]>('/api/asientos', { params });
  }

  asiento(id: number): Observable<AsientoDetalle> {
    return this.http.get<AsientoDetalle>(`/api/asientos/${id}`);
  }

  balance(): Observable<Balance> {
    return this.http.get<Balance>('/api/balance');
  }

  resumenConciliacion(): Observable<ResumenConciliacion> {
    return this.http.get<ResumenConciliacion>('/api/conciliacion/resumen');
  }

  importarCsv(formato: FormatoCsv, archivo: File): Observable<ResultadoImportacion> {
    const form = new FormData();
    form.append('archivo', archivo, archivo.name);
    return this.http.post<ResultadoImportacion>('/api/conciliacion/importaciones', form, {
      params: new HttpParams().set('formato', formato),
    });
  }

  conciliar(): Observable<ResultadoConciliacion> {
    return this.http.post<ResultadoConciliacion>('/api/conciliacion/conciliar', {});
  }

  registrarArqueo(request: RegistrarArqueo): Observable<ResultadoArqueo> {
    return this.http.post<ResultadoArqueo>('/api/conciliacion/arqueos', request);
  }
}
