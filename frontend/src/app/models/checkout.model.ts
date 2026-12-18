export interface CheckoutItemRequest {
  productId: number;
  quantity: number;
}

export interface CheckoutRequest {
  customerName: string;
  customerEmail: string;
  items: CheckoutItemRequest[];
}

export interface CheckoutResponse {
  orderId: number;
  checkoutUrl: string;
  stripeSessionId: string;
}

export interface OrderStatusResponse {
  orderId: number;
  status: 'Pending' | 'Paid' | 'Failed' | 'Cancelled';
  totalInPaise: number;
  currency: string;
  createdAt: string;
  paidAt: string | null;
}
