export type Role = 'User' | 'Provider' | 'Admin';

export interface AuthUser {
  id: number;
  fullName: string;
  email: string;
  mobile: string;
  /** yyyy-MM-dd, set the first time the user books an age-restricted venue */
  dateOfBirth?: string | null;
  /** /uploads/avatars/... path of the profile picture (null = show initials) */
  profileImageUrl?: string | null;
  /** Account still uses a published demo password: only the profile page works until it is changed. */
  mustChangePassword?: boolean;
  /** Customers: their country decides membership plans and currency. */
  countryId?: number | null;
  country?: string | null;
  currencyCode?: string | null;
  /** Customers: active membership name, and how many days ahead they can book (14 standard). */
  membershipPlan?: string | null;
  bookAheadDays?: number;
  /** Providers: current plan, when the free trial ends, and whether the trial is over (reminders). */
  planName?: string | null;
  planEndsAt?: string | null;
  trialEndsAt?: string | null;
  trialEnded?: boolean;
  role: Role;
  providerId?: number | null;
  businessName?: string | null;
  providerStatus?: 'Pending' | 'Approved' | 'Rejected' | 'Blocked' | null;
  rejectionReason?: string | null;
}

export interface AuthResponse {
  token: string;
  user: AuthUser;
}

export interface Country {
  id: number;
  name: string;
  code: string;
  currencyCode: string;
  currencySymbol: string;
  timezone: string;
  isActive: boolean;
  /** Exchange rate fixed by the Super Admin: rupees for 1 unit of this currency (null = use the live rate). */
  inrPerUnit?: number | null;
  /** Live exchange rate (rupees for 1 unit), refreshed automatically. */
  autoInrPerUnit?: number | null;
  autoRateUpdatedAt?: string | null;
}

export interface NamedItem {
  id: number;
  name: string;
  /** states / cities / areas: false = switched off by the Super Admin (only in admin lists) */
  isActive?: boolean;
}

export interface Category {
  id: number;
  name: string;
  icon: string;
  description: string;
  isActive: boolean;
  /** bookings in this category ask for the number of guests (pubs) */
  asksGuestCount: boolean;
  /** minimum customer age for bookings in this category (null = no limit) */
  minimumAge: number | null;
}

export interface Slot {
  start: string;
  end: string;
  available: boolean;
  status: 'Available' | 'Booked' | 'Past';
}

export interface SlotsResult {
  facilityId: number;
  date: string;
  isClosed: boolean;
  closedReason: string | null;
  openTime: string | null;
  closeTime: string | null;
  slotDurationMinutes: number;
  pricePerSlot: number;
  currencyCode: string;
  slots: Slot[];
}

export interface Quote {
  facilityId: number;
  facilityName: string;
  date: string;
  startTime: string;
  endTime: string;
  slots: number;
  amount: number;
  discountAmount: number;
  finalAmount: number;
  currencyCode: string;
  couponCode: string | null;
  couponMessage: string | null;
  /** Part of discountAmount that comes from the customer's membership. */
  memberDiscount?: number;
  memberPlan?: string | null;
  /** Paid online (Razorpay) when booking: the venue's advance %, or the full amount at 100%. */
  advanceAmount?: number;
  /** The venue's advance % (10-100). */
  advancePercent?: number;
  /** Paid at the venue (0 when advancePercent is 100). */
  balanceAtVenue?: number;
}

/** A subscription plan as one country sees it (price in that country's currency; null = no price there). */
export interface PlanOffer {
  id: number;
  name: string;
  audience: 'Provider' | 'User';
  isFree: boolean;
  monthlyPrice: number | null;
  currencyCode: string;
  features: string;
  maxFacilities: number;
  commissionPercent: number;
  bookingDiscountPercent: number;
  bookAheadDays: number;
  freeLateCancellation: boolean;
  /** Days the plan stays active (free plans: trial length); 0 = no end. */
  activeDays: number;
}

export type BookingStatus = 'Pending' | 'Confirmed' | 'Completed' | 'Cancelled';
export type PaymentStatus = 'Pending' | 'Paid' | 'Refunded' | 'Failed' | 'Verifying' | 'AdvancePaid';
export type PaymentMethod = 'Online' | 'Cash' | 'DirectUpi';

export interface Booking {
  id: number;
  bookingNumber: string;
  bookingDate: string;
  startTime: string;
  endTime: string;
  amount: number;
  discountAmount: number;
  finalAmount: number;
  commissionPercent: number;
  commissionAmount: number;
  providerEarning: number;
  currencyCode: string;
  couponCode: string | null;
  /** direct UPI / bank advance */
  advanceAmount: number;
  paidAmount: number;
  balanceAmount: number;
  paymentReference: string | null;
  paymentProofUrl: string | null;
  /** A payment screenshot exists: open it with GET /bookings/{id}/payment-proof. */
  hasPaymentProof: boolean;
  paymentSubmittedAt: string | null;
  paymentRejectReason: string | null;
  paymentMethod: PaymentMethod;
  paymentStatus: PaymentStatus;
  bookingStatus: BookingStatus;
  guests: number | null;
  minimumAge: number | null;
  notes: string | null;
  cancelReason: string | null;
  createdAt: string;
  userId: number;
  userName: string;
  userEmail: string;
  userMobile: string;
  providerId: number;
  providerName: string;
  providerAddress: string;
  providerMobile: string;
  city: string;
  country: string;
  facilityId: number;
  facilityName: string;
  categoryName: string;
  categoryIcon: string;
  hasReview: boolean;
  transactionRef: string | null;
  /** Refunded (or being refunded) so far; failed refunds are not counted. */
  refundedAmount?: number;
  /** Status of the latest refund (null = none). */
  refundStatus?: RefundStatus | null;
}

export type RefundStatus = 'Pending' | 'Processed' | 'Failed' | 'Manual' | 'Completed';

export const REFUND_STATUS_LABEL: Record<RefundStatus, string> = {
  Pending: 'Refund started (5–7 working days)',
  Processed: 'Refunded',
  Failed: 'Refund failed – X-Zone support is on it',
  Manual: 'Venue will refund directly',
  Completed: 'Refunded by venue',
};

/** Badge colour for a refund status (existing .badge classes). */
export const REFUND_STATUS_CLS: Record<RefundStatus, string> = {
  Pending: 'amber',
  Processed: 'cyan',
  Failed: 'red',
  Manual: 'amber',
  Completed: 'cyan',
};

export interface RefundDto {
  id: number;
  bookingId: number;
  bookingNumber: string;
  bookingDate: string;
  startTime: string;
  facilityName: string;
  providerId: number;
  providerName: string;
  userId: number;
  userName: string;
  bookingAmount: number;
  amount: number;
  currencyCode: string;
  percent: number;
  status: RefundStatus;
  initiatedBy: 'Customer' | 'Provider' | 'Admin' | 'System';
  reason: string | null;
  /** Razorpay refund id (rfnd_...) */
  gatewayRefundId: string | null;
  /** Razorpay payment id (pay_...) */
  paymentRef: string | null;
  failureReason: string | null;
  createdAt: string;
  processedAt: string | null;
}

/** GET /bookings/{id}/cancel-preview */
export interface CancelPreview {
  canCancel: boolean;
  hoursBeforeStart: number;
  paid: number;
  refundPercent: number;
  refundAmount: number;
  currencyCode: string;
  /** true only for older DirectUpi bookings (the venue pays the refund back itself) */
  refundedByVenue: boolean;
  policy: string;
}

/** What X-Zone owes a venue from online booking money. */
export interface SettlementSummary {
  providerId: number;
  providerName: string;
  currencyCode: string;
  collectedOnline: number;
  refunded: number;
  commission: number;
  /** venue share for bookings whose date has passed / completed / cancelled */
  venueShareAvailable: number;
  /** venue share for upcoming bookings (may still be refunded) */
  venueShareHeld: number;
  /** already paid out to the venue */
  settled: number;
  /** venueShareAvailable - settled; negative = the venue owes X-Zone */
  balanceDue: number;
}

export interface SettlementPayout {
  id: number;
  amount: number;
  currencyCode: string;
  reference: string;
  note: string | null;
  paidAt: string;
}

export interface PayoutTo {
  upiId: string | null;
  accountHolderName: string | null;
  bankName: string | null;
  accountNumber: string | null;
  ifscCode: string | null;
  branchName?: string | null;
}

/** GET /provider/settlements and GET /admin/settlements/{providerId} */
export interface SettlementDetail {
  summary: SettlementSummary;
  payouts: SettlementPayout[];
  payoutTo: PayoutTo;
}

/** 24 -> "1 day", 48 -> "2 days", 6 -> "6 hours" (same wording as the API). */
function policyHours(h: number): string {
  return h >= 24 && h % 24 === 0 ? `${h / 24} day${h === 24 ? '' : 's'}` : `${h} hour${h === 1 ? '' : 's'}`;
}

/**
 * The venue's cancellation policy in plain words (matches the API's refundPolicy text).
 * Missing values fall back to the API defaults (full refund 24 h before, 50% 6 h before).
 */
export function refundPolicyText(
  v: { fullRefundHours?: number | null; partialRefundHours?: number | null; partialRefundPercent?: number | null } | null | undefined,
): string {
  const full = Number(v?.fullRefundHours ?? 24);
  const partial = Number(v?.partialRefundHours ?? 6);
  const pct = Number(v?.partialRefundPercent ?? 50);
  const head = `Full refund if you cancel at least ${policyHours(full)} before the start`;
  if (pct > 0 && partial < full) return `${head}; ${pct}% refund if at least ${policyHours(partial)} before; no refund after that.`;
  return full === 0 ? 'Full refund any time before the start.' : `${head}; no refund after that.`;
}

export interface AppNotification {
  id: number;
  title: string;
  message: string;
  link: string | null;
  isRead: boolean;
  createdAt: string;
}

export const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

export const PAYMENT_METHOD_LABEL: Record<PaymentMethod, string> = {
  Online: 'Online (Razorpay)',
  Cash: 'Pay at venue',
  DirectUpi: 'UPI / Bank to venue',
};
