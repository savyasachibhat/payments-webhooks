import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Orders } from '../services/orders';
import { OrderStatusResponse } from '../models/checkout.model';

@Component({
  selector: 'app-checkout-success',
  standalone: true,
  imports: [CommonModule, RouterLink],
  templateUrl: './checkout-success.html',
  styleUrl: './checkout-success.css'
})
export class CheckoutSuccess implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly ordersService = inject(Orders);

  readonly order = signal<OrderStatusResponse | null>(null);
  readonly isLoading = signal(true);

  ngOnInit(): void {
    const orderId = Number(this.route.snapshot.queryParamMap.get('orderId'));

    if (!orderId) {
      this.isLoading.set(false);
      return;
    }

    // Stripe's webhook sometimes arrives a moment after the shopper's browser does - a couple
    // of quick retries covers that without making the shopper manually refresh the page.
    this.pollUntilPaidOrGiveUp(orderId, 5);
  }

  private pollUntilPaidOrGiveUp(orderId: number, attemptsLeft: number): void {
    this.ordersService.getStatus(orderId).subscribe({
      next: (order) => {
        this.order.set(order);
        this.isLoading.set(false);

        if (order.status === 'Pending' && attemptsLeft > 0) {
          setTimeout(() => this.pollUntilPaidOrGiveUp(orderId, attemptsLeft - 1), 1500);
        }
      },
      error: () => this.isLoading.set(false)
    });
  }
}
