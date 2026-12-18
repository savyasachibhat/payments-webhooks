import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { CheckoutRequest, CheckoutResponse } from '../models/checkout.model';

@Injectable({ providedIn: 'root' })
export class Checkout {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/checkout`;

  /**
   * The caller decides the idempotency key (usually one generated when the "Proceed to
   * checkout" button is first clicked, then reused if that same attempt is retried) - so a
   * double-click or a dropped connection doesn't create two orders for one purchase.
   */
  create(request: CheckoutRequest, idempotencyKey: string): Observable<CheckoutResponse> {
    const headers = new HttpHeaders({ 'Idempotency-Key': idempotencyKey });
    return this.http.post<CheckoutResponse>(this.baseUrl, request, { headers });
  }
}
