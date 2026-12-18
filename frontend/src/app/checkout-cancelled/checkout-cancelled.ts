import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-checkout-cancelled',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './checkout-cancelled.html',
  styleUrl: './checkout-cancelled.css'
})
export class CheckoutCancelled {}
