import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core/api.service';
import { ToastService } from '../core/toast.service';
import { RazorpayCard } from './razorpay-card';

interface EmailStatus {
  enabled: boolean;
  source: string | null;
  host: string | null;
  port: number | null;
  enableSsl: boolean;
  user: string | null;
  from: string | null;
  passwordSaved: boolean;
  passwordHint: string | null;
}

type Channel = 'sms' | 'whatsapp';

interface TwilioStatus {
  enabled: boolean;
  accountSid: string | null;
  authTokenSaved: boolean;
  authTokenHint: string | null;
  smsFrom: string | null;
  whatsAppFrom: string | null;
  channel: Channel | null;
  defaultDialCode: string | null;
  bookingToCustomer: boolean;
  bookingToVenue: boolean;
  passwordReset: boolean;
  templates: { customer?: string | null; venue?: string | null; reset?: string | null } | null;
  mode: string | null;
}

interface ZiaStatus {
  enabled: boolean;
  switchedOn: boolean;
  geminiKeySaved: boolean;
  geminiKeyHint: string | null;
  anthropicKeySaved: boolean;
  anthropicKeyHint: string | null;
  serverConnected: boolean;
  serverSecretSet: boolean;
}

interface IntegrationsStatus {
  email: EmailStatus;
  twilio: TwilioStatus;
}

type Busy = 'save' | 'remove' | 'test' | null;

/**
 * Super Admin: outside services the site uses — Razorpay (online payments), email (SMTP) and SMS / WhatsApp (Twilio).
 * Secrets are never sent back: the server only says whether one is saved and shows its last digits.
 */
@Component({
  selector: 'app-admin-integrations',
  imports: [FormsModule, RazorpayCard],
  template: `
    <div class="page-head">
      <div>
        <h1>Integrations</h1>
        <p class="muted">Keys and settings for the services the site uses to take payments, send emails, SMS and WhatsApp messages, and run the Xyra assistant.</p>
      </div>
    </div>

    <app-razorpay-card />

    <!-- ---------------------------------------------------------------- Email (SMTP) -->
    <div class="card mb">
      <div class="card-head">
        <h3>✉️ Email (SMTP)</h3>
        @if (email(); as e) {
          @if (e.enabled) { <span class="badge cyan">✔ ON</span> } @else { <span class="badge red">OFF</span> }
        }
      </div>
      @if (email(); as e) {
        <p class="small muted">Used to send password-reset codes. Zoho Mail: host <code>smtp.zoho.in</code>, port <code>587</code>, SSL on, and use an app password
          (not your normal Zoho password).@if (e.source) { Settings from: {{ e.source }}. }</p>
        @if (!e.enabled) {
          <div class="alert warn">⚠ Email is off: password-reset codes can't be sent by email until you add the mail server below.</div>
        }
        <div class="form-grid">
          <div class="field"><label for="em-host">Host</label><input id="em-host" [(ngModel)]="ef.host" placeholder="smtp.zoho.in" autocomplete="off" /></div>
          <div class="field"><label for="em-port">Port</label><input id="em-port" type="number" min="1" max="65535" [(ngModel)]="ef.port" placeholder="587" /></div>
          <div class="field full"><label class="check"><input type="checkbox" [(ngModel)]="ef.enableSsl" /> Use SSL/TLS</label></div>
          <div class="field"><label for="em-user">Username</label><input id="em-user" [(ngModel)]="ef.user" placeholder="noreply@yourdomain.com" autocomplete="off" /></div>
          <div class="field"><label for="em-pass">Password</label><input id="em-pass" type="password" [(ngModel)]="ef.password" autocomplete="new-password"
            [placeholder]="e.passwordSaved ? 'Saved (' + (e.passwordHint || '••••') + ') – leave empty to keep' : 'App password'" /></div>
          <div class="field"><label for="em-from">From address</label><input id="em-from" [(ngModel)]="ef.from" placeholder="noreply@yourdomain.com" autocomplete="off" /></div>
        </div>
        <div class="btn-row">
          <button class="btn primary" [disabled]="!!emailBusy()" (click)="saveEmail()">{{ emailBusy() === 'save' ? 'Saving…' : 'Save' }}</button>
          @if (e.source?.startsWith('website')) {
            <button class="btn danger-outline" [disabled]="!!emailBusy()" (click)="removeEmail()">{{ emailBusy() === 'remove' ? 'Removing…' : 'Remove' }}</button>
          }
        </div>

        <h4 class="mt">Send a test email</h4>
        <div class="inline-form">
          <div class="field"><label for="em-to">Send to</label><input id="em-to" type="email" [(ngModel)]="emailTo" placeholder="you@example.com" (keyup.enter)="testEmail()" /></div>
          <button class="btn outline" [disabled]="!!emailBusy() || !emailTo.trim()" (click)="testEmail()">{{ emailBusy() === 'test' ? 'Sending…' : 'Send test email' }}</button>
        </div>
        <p class="small muted mt-sm">Save first: the test uses the saved settings.</p>
      } @else {
        <p class="muted">Loading…</p>
      }
    </div>

    <!-- ---------------------------------------------------------------- SMS / WhatsApp (Twilio) -->
    <div class="card mb">
      <div class="card-head">
        <h3>📱 SMS / WhatsApp (Twilio)</h3>
        @if (twilio(); as t) {
          <span class="btn-row">
            @if (t.mode) { <span class="small muted">{{ t.mode }}</span> }
            @if (t.enabled) { <span class="badge cyan">✔ ON · {{ t.channel === 'whatsapp' ? 'WhatsApp' : 'SMS' }}</span> } @else { <span class="badge red">OFF</span> }
          </span>
        }
      </div>
      @if (twilio(); as t) {
        <p class="small muted">Booking messages and password-reset codes by SMS or WhatsApp. Twilio Console → Account Info has the Account SID and Auth Token;
          they are checked with Twilio before they are saved. Amounts in SMS use "Rs." to keep messages short.</p>
        <div class="form-grid">
          <div class="field"><label for="tw-sid">Account SID</label><input id="tw-sid" [(ngModel)]="tf.accountSid" placeholder="ACxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx" autocomplete="off" /></div>
          <div class="field"><label for="tw-token">Auth Token</label><input id="tw-token" type="password" [(ngModel)]="tf.authToken" autocomplete="new-password"
            [placeholder]="t.authTokenSaved ? 'Saved (' + (t.authTokenHint || '••••') + ') – leave empty to keep' : 'Auth Token'" /></div>
          <div class="field full">
            <label id="tw-channel">Send by</label>
            <div class="btn-row" role="group" aria-labelledby="tw-channel">
              <button type="button" class="btn sm" [class.primary]="tf.channel === 'sms'" [class.outline]="tf.channel !== 'sms'"
                [attr.aria-pressed]="tf.channel === 'sms'" (click)="tf.channel = 'sms'">💬 SMS</button>
              <button type="button" class="btn sm" [class.primary]="tf.channel === 'whatsapp'" [class.outline]="tf.channel !== 'whatsapp'"
                [attr.aria-pressed]="tf.channel === 'whatsapp'" (click)="tf.channel = 'whatsapp'">🟢 WhatsApp</button>
            </div>
          </div>
          <div class="field"><label for="tw-sms">SMS number</label><input id="tw-sms" type="tel" [(ngModel)]="tf.smsFrom" placeholder="+14155550100" autocomplete="off" /></div>
          <div class="field"><label for="tw-wa">WhatsApp sender number</label><input id="tw-wa" type="tel" [(ngModel)]="tf.whatsAppFrom" placeholder="+14155238886" autocomplete="off" /></div>
          <div class="field"><label for="tw-dial">Default country code</label><input id="tw-dial" [(ngModel)]="tf.defaultDialCode" placeholder="+91" autocomplete="off" />
            <span class="small muted">For mobile numbers saved without one.</span></div>
        </div>

        <h4>What to send</h4>
        <div class="field"><label class="check"><input type="checkbox" [(ngModel)]="tf.bookingToCustomer" /> Booking messages to customers (confirmed, cancelled, refunded)</label></div>
        <div class="field"><label class="check"><input type="checkbox" [(ngModel)]="tf.bookingToVenue" /> New-booking / cancellation messages to venues</label></div>
        <div class="field"><label class="check"><input type="checkbox" [(ngModel)]="tf.passwordReset" /> Password reset code by SMS/WhatsApp</label></div>

        @if (tf.channel === 'whatsapp') {
          <div class="card soft mb">
            <h4 style="margin-top:0">WhatsApp templates</h4>
            <p class="small muted">WhatsApp business messages need templates approved by Meta. In Twilio → Content Template Builder, create one template with a single
              variable <code>{{ templateVar }}</code> for each message type and paste its Content SID (<code>HX…</code>) here.
              These are optional: without them messages are sent as plain text, which works in the Twilio sandbox and within 24 hours of the user's last message.</p>
            <div class="form-grid">
              <div class="field"><label for="tw-tc">Customer template</label><input id="tw-tc" [(ngModel)]="tf.templates.customer" placeholder="HXxxxxxxxxxxxxxxxx" autocomplete="off" /></div>
              <div class="field"><label for="tw-tv">Venue template</label><input id="tw-tv" [(ngModel)]="tf.templates.venue" placeholder="HXxxxxxxxxxxxxxxxx" autocomplete="off" /></div>
              <div class="field"><label for="tw-tr">Password-reset template</label><input id="tw-tr" [(ngModel)]="tf.templates.reset" placeholder="HXxxxxxxxxxxxxxxxx" autocomplete="off" /></div>
            </div>
            <p class="small muted" style="margin-bottom:0">If WhatsApp fails, the message is sent by SMS when an SMS number is set.</p>
          </div>
        }

        <div class="btn-row">
          <button class="btn primary" [disabled]="!!twBusy()" (click)="saveTwilio()">{{ twBusy() === 'save' ? 'Checking with Twilio…' : 'Save' }}</button>
          @if (t.enabled || t.accountSid) {
            <button class="btn danger-outline" [disabled]="!!twBusy()" (click)="removeTwilio()">{{ twBusy() === 'remove' ? 'Removing…' : 'Remove' }}</button>
          }
        </div>

        <h4 class="mt">Send a test message</h4>
        <div class="inline-form">
          <div class="field"><label for="tw-to">Mobile number</label><input id="tw-to" type="tel" [(ngModel)]="twTo" placeholder="+919876543210" (keyup.enter)="testTwilio()" /></div>
          <button class="btn outline" [disabled]="!!twBusy() || !twTo.trim()" (click)="testTwilio()">{{ twBusy() === 'test' ? 'Sending…' : 'Send test' }}</button>
        </div>
        <p class="small muted mt-sm">Save first: the test uses the saved settings and the chosen channel.</p>
      } @else {
        <p class="muted">Loading…</p>
      }
    </div>

    <!-- ---------------------------------------------------------------- Xyra AI voice assistant -->
    <div class="card mb">
      <div class="card-head">
        <h3>🎙️ Xyra · AI voice assistant</h3>
        @if (zia(); as z) {
          <span class="btn-row">
            @if (z.enabled) { <span class="small muted">{{ z.serverConnected ? 'Xyra server connected' : 'Xyra server not connected' }}</span> }
            @if (z.enabled) { <span class="badge cyan">✔ ON{{ z.anthropicKeySaved ? ' · tasks' : '' }}</span> } @else { <span class="badge red">OFF</span> }
          </span>
        }
      </div>
      @if (zia(); as z) {
        <p class="small muted">Xyra answers questions about X-Zone by voice or text and, with the Anthropic key, does tasks in the app. Keys are checked with Google and
          Anthropic before they are saved; Xyra uses a change within 30 seconds. Usage is billed by Google and Anthropic to the accounts these keys belong to.</p>
        @if (!z.serverSecretSet) {
          <div class="alert warn">⚠ The server settings file has no <code>Zia:ServiceSecret</code>, so the Xyra server can't read these keys. Add the same secret there and in Xyra's settings.</div>
        } @else if (!z.geminiKeySaved) {
          <div class="alert warn">⚠ Xyra is off until you add a Google Gemini API key below.</div>
        }
        <div class="form-grid">
          <div class="field full"><label class="check"><input type="checkbox" [(ngModel)]="zf.enabled" /> Xyra is on (show the Xyra button on the site)</label></div>
          <div class="field"><label for="zia-gemini">Google Gemini API key (voice and chat)</label>
            <input id="zia-gemini" type="password" [(ngModel)]="zf.geminiKey" autocomplete="new-password"
              [placeholder]="z.geminiKeySaved ? 'Saved (' + (z.geminiKeyHint || '••••') + ') – leave empty to keep' : 'AIza…'" />
            <span class="small muted">Google AI Studio → Get API key. Turn on billing for its project before going live.</span></div>
          <div class="field"><label for="zia-anthropic">Anthropic API key (tasks, optional)</label>
            <input id="zia-anthropic" type="password" [(ngModel)]="zf.anthropicKey" autocomplete="new-password"
              [placeholder]="z.anthropicKeySaved ? 'Saved (' + (z.anthropicKeyHint || '••••') + ') – leave empty to keep' : 'sk-ant-…'" />
            <span class="small muted">Claude Console → API keys. Without it Xyra only answers questions.</span></div>
        </div>
        <div class="btn-row">
          <button class="btn primary" [disabled]="!!ziaBusy()" (click)="saveZia()">{{ ziaBusy() === 'save' ? 'Checking keys…' : 'Save' }}</button>
          @if (z.anthropicKeySaved) {
            <button class="btn danger-outline" [disabled]="!!ziaBusy()" (click)="removeZia('anthropic')">{{ ziaBusy() === 'remove' ? 'Removing…' : 'Remove Anthropic key' }}</button>
          }
          @if (z.geminiKeySaved) {
            <button class="btn danger-outline" [disabled]="!!ziaBusy()" (click)="removeZia('all')">Remove all keys</button>
          }
        </div>
      } @else {
        <p class="muted">Loading…</p>
      }
    </div>
  `,
})
export class AdminIntegrationsPage implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);

  email = signal<EmailStatus | null>(null);
  twilio = signal<TwilioStatus | null>(null);
  emailBusy = signal<Busy>(null);
  twBusy = signal<Busy>(null);

  /** email form */
  ef = { host: '', port: 587 as number | null, enableSsl: true, user: '', password: '', from: '' };
  emailTo = '';

  /** Twilio form */
  tf = {
    accountSid: '',
    authToken: '',
    smsFrom: '',
    whatsAppFrom: '',
    channel: 'sms' as Channel,
    defaultDialCode: '+91',
    bookingToCustomer: true,
    bookingToVenue: true,
    passwordReset: true,
    templates: { customer: '', venue: '', reset: '' },
  };
  twTo = '';

  /** Xyra form */
  zia = signal<ZiaStatus | null>(null);
  ziaBusy = signal<Busy>(null);
  zf = { enabled: true, geminiKey: '', anthropicKey: '' };
  /** shown literally in the WhatsApp template note (braces can't be written in the template) */
  readonly templateVar = '{{1}}';

  ngOnInit(): void {
    this.api.get<IntegrationsStatus>('/admin/integrations').subscribe({
      next: (r) => {
        this.setEmail(r.email);
        this.setTwilio(r.twilio);
      },
      error: (e) => this.toast.error(errMsg(e)),
    });
    this.api.get<ZiaStatus>('/admin/integrations/zia').subscribe({
      next: (z) => this.setZia(z),
      error: (e) => this.toast.error(errMsg(e)),
    });
  }

  // ---------------------------------------------------------------- Xyra

  private setZia(z: ZiaStatus): void {
    this.zia.set(z);
    this.zf = { enabled: z.switchedOn, geminiKey: '', anthropicKey: '' };
  }

  saveZia(): void {
    const body = { geminiKey: this.zf.geminiKey.trim(), anthropicKey: this.zf.anthropicKey.trim(), enabled: this.zf.enabled };
    this.ziaBusy.set('save');
    this.api.post<ZiaStatus>('/admin/integrations/zia', body).subscribe({
      next: (z) => {
        this.ziaBusy.set(null);
        this.setZia(z);
        this.toast.success(z.enabled ? 'Xyra saved. It uses the new settings within 30 seconds.' : 'Xyra saved. Xyra is off.');
      },
      error: (err) => {
        this.ziaBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  removeZia(which: 'anthropic' | 'all'): void {
    const question = which === 'all' ? 'Remove both Xyra keys? Xyra stops working on the site.' : 'Remove the Anthropic key? Xyra keeps answering questions but stops doing tasks.';
    if (!confirm(question)) return;
    this.ziaBusy.set('remove');
    this.api.post<ZiaStatus>(`/admin/integrations/zia/remove?which=${which}`).subscribe({
      next: (z) => {
        this.ziaBusy.set(null);
        this.setZia(z);
        this.toast.show(which === 'all' ? 'Xyra keys removed. Xyra is off.' : 'Anthropic key removed. Xyra no longer does tasks.');
      },
      error: (err) => {
        this.ziaBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  // ---------------------------------------------------------------- email

  private setEmail(e: EmailStatus): void {
    this.email.set(e);
    this.ef = {
      host: e.host ?? '',
      port: e.port ?? 587,
      enableSsl: e.enableSsl ?? true,
      user: e.user ?? '',
      password: '',
      from: e.from ?? '',
    };
  }

  saveEmail(): void {
    const f = this.ef;
    const body = {
      host: f.host.trim(),
      port: Number(f.port) || 0,
      enableSsl: f.enableSsl,
      user: f.user.trim(),
      password: f.password,
      from: f.from.trim(),
    };
    this.emailBusy.set('save');
    this.api.post<EmailStatus | IntegrationsStatus>('/admin/integrations/email', body).subscribe({
      next: (r) => {
        this.emailBusy.set(null);
        const e = pick<EmailStatus>(r, 'email');
        this.setEmail(e);
        this.toast.success(e.enabled ? 'Email settings saved. Send a test email to check them.' : 'Email settings saved.');
      },
      error: (err) => {
        this.emailBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  removeEmail(): void {
    if (!confirm('Remove the email settings saved on the website? The settings in the server settings file are used again (if any).')) return;
    this.emailBusy.set('remove');
    this.api.post<EmailStatus | IntegrationsStatus>('/admin/integrations/email/remove').subscribe({
      next: (r) => {
        this.emailBusy.set(null);
        const e = pick<EmailStatus>(r, 'email');
        this.setEmail(e);
        this.toast.show(e.enabled ? 'Removed; the email settings in the server settings file are used.' : 'Email settings removed. Email is off.');
      },
      error: (err) => {
        this.emailBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  testEmail(): void {
    const to = this.emailTo.trim();
    if (!to || this.emailBusy()) return;
    this.emailBusy.set('test');
    this.api.post<{ message?: string }>('/admin/integrations/email/test', { to }).subscribe({
      next: (r) => {
        this.emailBusy.set(null);
        this.toast.success(r?.message || `Test email sent to ${to}.`);
      },
      error: (err) => {
        this.emailBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  // ---------------------------------------------------------------- Twilio

  private setTwilio(t: TwilioStatus): void {
    this.twilio.set(t);
    this.tf = {
      accountSid: t.accountSid ?? '',
      authToken: '',
      smsFrom: t.smsFrom ?? '',
      whatsAppFrom: t.whatsAppFrom ?? '',
      channel: t.channel === 'whatsapp' ? 'whatsapp' : 'sms',
      defaultDialCode: t.defaultDialCode ?? '+91',
      bookingToCustomer: t.bookingToCustomer ?? true,
      bookingToVenue: t.bookingToVenue ?? true,
      passwordReset: t.passwordReset ?? true,
      templates: {
        customer: t.templates?.customer ?? '',
        venue: t.templates?.venue ?? '',
        reset: t.templates?.reset ?? '',
      },
    };
  }

  saveTwilio(): void {
    const f = this.tf;
    const body = {
      accountSid: f.accountSid.trim(),
      authToken: f.authToken.trim(),
      smsFrom: f.smsFrom.trim(),
      whatsAppFrom: f.whatsAppFrom.trim(),
      channel: f.channel,
      defaultDialCode: f.defaultDialCode.trim(),
      bookingToCustomer: f.bookingToCustomer,
      bookingToVenue: f.bookingToVenue,
      passwordReset: f.passwordReset,
      templates: {
        customer: f.templates.customer.trim(),
        venue: f.templates.venue.trim(),
        reset: f.templates.reset.trim(),
      },
    };
    this.twBusy.set('save');
    this.api.post<TwilioStatus | IntegrationsStatus>('/admin/integrations/twilio', body).subscribe({
      next: (r) => {
        this.twBusy.set(null);
        const t = pick<TwilioStatus>(r, 'twilio');
        this.setTwilio(t);
        this.toast.success(t.enabled ? 'Twilio saved. Send a test message to check it.' : 'Twilio settings saved.');
      },
      error: (err) => {
        this.twBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  removeTwilio(): void {
    if (!confirm('Remove the Twilio settings? SMS and WhatsApp messages stop.')) return;
    this.twBusy.set('remove');
    this.api.post<TwilioStatus | IntegrationsStatus>('/admin/integrations/twilio/remove').subscribe({
      next: (r) => {
        this.twBusy.set(null);
        const t = pick<TwilioStatus>(r, 'twilio');
        this.setTwilio(t);
        this.toast.show(t.enabled ? 'Removed; the Twilio settings in the server settings file are used.' : 'Twilio settings removed.');
      },
      error: (err) => {
        this.twBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }

  testTwilio(): void {
    const to = this.twTo.trim();
    if (!to || this.twBusy()) return;
    this.twBusy.set('test');
    this.api.post<{ message?: string }>('/admin/integrations/twilio/test', { to }).subscribe({
      next: (r) => {
        this.twBusy.set(null);
        this.toast.success(r?.message || `Test message sent to ${to}.`);
      },
      error: (err) => {
        this.twBusy.set(null);
        this.toast.error(errMsg(err));
      },
    });
  }
}

/** Save / remove return the status of that integration; accept the full { email, twilio } object too. */
function pick<T>(r: unknown, key: 'email' | 'twilio'): T {
  const o = r as Record<string, unknown>;
  return (o && typeof o === 'object' && key in o ? o[key] : r) as T;
}
