import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { OrderStatusResponse } from '../models/checkout.model';

@Injectable({ providedIn: 'root' })
export class Orders {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/orders`;

  getStatus(orderId: number): Observable<OrderStatusResponse> {
    return this.http.get<OrderStatusResponse>(`${this.baseUrl}/${orderId}`);
  }
}
