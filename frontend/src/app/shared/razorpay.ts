import { NgZone } from '@angular/core';

/** What the API returns from a ".../razorpay/order" call (plans and bookings). */
export interface RazorpayOrder {
  keyId: string;
  orderId: string;
  /** subunits (paise) */
  amount: number;
  currency: string;
  /** true when Razorpay charges rupees instead of the payer's own currency (that currency isn't enabled on the account) */
  converted?: boolean;
  /** what is charged, in `currency` (rupees when converted) */
  chargedAmount?: number;
  name: string;
  description: string;
  prefill: { name: string | null; email: string | null; contact: string | null };
}

/** Checkout success values, ready to POST to a ".../razorpay/verify" route. */
export interface RazorpayResult {
  orderId: string;
  paymentId: string;
  signature: string;
}

export interface RazorpayHandlers {
  /** Payment taken: verify it with the server. */
  success: (r: RazorpayResult) => void;
  /** The payer closed Checkout without paying. */
  dismiss: () => void;
  /** A payment attempt failed (Checkout stays open so they can try again). */
  failed: (message: string) => void;
}

let razorpayScript: Promise<void> | null = null;

/** Loads Razorpay Checkout (checkout.js) once, only when someone pays. */
export function loadRazorpay(): Promise<void> {
  if ((window as any).Razorpay) return Promise.resolve();
  razorpayScript ??= new Promise<void>((resolve, reject) => {
    const s = document.createElement('script');
    s.src = 'https://checkout.razorpay.com/v1/checkout.js';
    s.async = true;
    s.onload = () => resolve();
    s.onerror = () => {
      razorpayScript = null;
      s.remove();
      reject(new Error('Razorpay script failed to load'));
    };
    document.head.appendChild(s);
  });
  return razorpayScript;
}

/** Opens Razorpay Checkout for a server-made order. Callbacks run inside Angular's zone. */
export function openRazorpay(zone: NgZone, o: RazorpayOrder, h: RazorpayHandlers): void {
  const rzp = new (window as any).Razorpay({
    key: o.keyId,
    order_id: o.orderId,
    amount: o.amount,
    currency: o.currency,
    name: o.name,
    description: o.description,
    image: '/logo-mark.png',
    prefill: { name: o.prefill?.name ?? '', email: o.prefill?.email ?? '', contact: o.prefill?.contact ?? '' },
    theme: { color: '#06b6d4' },
    handler: (r: { razorpay_order_id: string; razorpay_payment_id: string; razorpay_signature: string }) =>
      zone.run(() => h.success({ orderId: r.razorpay_order_id, paymentId: r.razorpay_payment_id, signature: r.razorpay_signature })),
    modal: { ondismiss: () => zone.run(() => h.dismiss()) },
  });
  rzp.on('payment.failed', (r: any) => zone.run(() => h.failed(r?.error?.description || 'The payment failed. Please try again.')));
  rzp.open();
}
