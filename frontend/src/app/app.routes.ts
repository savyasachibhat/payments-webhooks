import { Routes } from '@angular/router';
import { Catalog } from './catalog/catalog';
import { CheckoutSuccess } from './checkout-success/checkout-success';
import { CheckoutCancelled } from './checkout-cancelled/checkout-cancelled';

export const routes: Routes = [
  { path: '', component: Catalog },
  { path: 'checkout/success', component: CheckoutSuccess },
  { path: 'checkout/cancelled', component: CheckoutCancelled },
  { path: '**', redirectTo: '' }
];
