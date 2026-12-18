import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Products } from '../services/products';
import { Checkout } from '../services/checkout';
import { Product } from '../models/product.model';

@Component({
  selector: 'app-catalog',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './catalog.html',
  styleUrl: './catalog.css'
})
export class Catalog implements OnInit {
  private readonly productsService = inject(Products);
  private readonly checkoutService = inject(Checkout);

  readonly products = signal<Product[]>([]);
  readonly quantities = signal<Record<number, number>>({});
  readonly customerName = signal('');
  readonly customerEmail = signal('');
  readonly isSubmitting = signal(false);
  readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.productsService.getAll().subscribe((products) => {
      this.products.set(products);
      this.quantities.set(Object.fromEntries(products.map((p) => [p.id, 0])));
    });
  }

  quantityFor(productId: number): number {
    return this.quantities()[productId] ?? 0;
  }

  setQuantity(productId: number, value: number): void {
    const clamped = Math.max(0, Math.min(100, Math.floor(value) || 0));
    this.quantities.set({ ...this.quantities(), [productId]: clamped });
  }

  formatRupees(priceInPaise: number): string {
    return `₹${(priceInPaise / 100).toFixed(2)}`;
  }

  get cartTotalInPaise(): number {
    return this.products().reduce(
      (total, product) => total + product.priceInPaise * this.quantityFor(product.id),
      0
    );
  }

  get hasItemsInCart(): boolean {
    return Object.values(this.quantities()).some((qty) => qty > 0);
  }

  proceedToCheckout(): void {
    this.errorMessage.set(null);

    const items = this.products()
      .filter((p) => this.quantityFor(p.id) > 0)
      .map((p) => ({ productId: p.id, quantity: this.quantityFor(p.id) }));

    if (items.length === 0 || !this.customerName() || !this.customerEmail()) {
      this.errorMessage.set('Add at least one item and fill in your name and email first.');
      return;
    }

    // Generated once per checkout attempt, so if this exact click gets resubmitted
    // (double-click, a flaky connection retrying), the backend treats it as the same attempt.
    const idempotencyKey = crypto.randomUUID();
    this.isSubmitting.set(true);

    this.checkoutService
      .create(
        { customerName: this.customerName(), customerEmail: this.customerEmail(), items },
        idempotencyKey
      )
      .subscribe({
        next: (response) => {
          window.location.href = response.checkoutUrl;
        },
        error: (err) => {
          this.isSubmitting.set(false);
          this.errorMessage.set(
            err?.error?.detail ?? 'Something went wrong starting checkout. Please try again.'
          );
        }
      });
  }
}
