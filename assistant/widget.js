// Floating voice-assistant button for any page. Add one line to the host page:
//   <script src="http://localhost:3000/widget.js" defer></script>
// The assistant itself runs in an iframe from the assistant server, so none of its code lives in the host project.
// If the assistant isn't running, the script simply fails to load and the page is unaffected.
(() => {
  if (window.top !== window || document.getElementById('xa-button')) return
  // Where this script came from: http://localhost:3000/ (Xyra directly) or https://<api>/xyra/ (through the X-Zone API).
  const BASE = new URL('.', document.currentScript.src).href, ORIGIN = new URL(BASE).origin
  const css = document.createElement('style')
  css.textContent = `
    #xa-button { position: fixed; right: 20px; bottom: 20px; z-index: 2147483000; width: 60px; height: 60px; border-radius: 50%;
      border: 0; padding: 0; cursor: pointer; display: grid; place-items: center; color: #fff; background: #021d33;
      box-shadow: 0 0 0 2px #021d33, 0 0 0 3.5px #7c4dff, 0 8px 26px #000a; transition: transform .15s }
    #xa-button .xa-sphere { position: absolute; inset: 4px; border-radius: 50%; overflow: hidden; isolation: isolate; background: #062a47;
      box-shadow: inset 4px 5px 12px #ffffff22, inset -6px -8px 16px #000a }
    #xa-button .xa-sphere i { position: absolute; left: -30%; top: 12%; width: 160%; height: 76%; border-radius: 50%; opacity: .65;
      animation: xa-band var(--d) ease-in-out var(--dl) infinite }
    #xa-button .xa-sphere i:nth-child(1) { background: #ff1f8f; --r: 0deg; --d: 7s; --dl: 0s }
    #xa-button .xa-sphere i:nth-child(2) { background: #7c4dff; --r: 120deg; --d: 9s; --dl: -4s }
    #xa-button .xa-sphere i:nth-child(3) { background: #3f5fe8; --r: 240deg; --d: 8s; --dl: -2s }
    @keyframes xa-band {
      0% { transform: rotate(var(--r)) translateY(-42%) scaleY(.5) }
      50% { transform: rotate(calc(var(--r) + 180deg)) translateY(30%) scaleY(1) }
      100% { transform: rotate(calc(var(--r) + 360deg)) translateY(-42%) scaleY(.5) } }
    #xa-button:hover { transform: scale(1.06) }
    #xa-button:focus-visible { outline: 3px solid #fff; outline-offset: 4px }
    #xa-button.live { animation: xa-pulse 1.6s infinite }
    @keyframes xa-pulse { 0% { box-shadow: 0 0 0 2px #021d33, 0 0 0 3.5px #ff1f8f, 0 0 0 4px #ff1f8f90 } 100% { box-shadow: 0 0 0 2px #021d33, 0 0 0 3.5px #ff1f8f, 0 0 0 20px #ff1f8f00 } }
    #xa-panel { position: fixed; right: 20px; bottom: 92px; z-index: 2147483000; width: min(400px, calc(100vw - 24px));
      height: min(640px, calc(100vh - 112px)); border: 1px solid #17395a; border-radius: 18px; overflow: hidden;
      box-shadow: 0 18px 60px #000a, 0 0 0 1px #7c4dff22; background: #021d33 }
    #xa-panel[hidden], #xa-button[hidden] { display: none }
    #xa-panel iframe { width: 100%; height: 100%; border: 0; display: block }
    @media (max-width: 520px) { #xa-panel { right: 12px; left: 12px; width: auto; bottom: 86px; height: calc(100vh - 100px) } }
    @media (prefers-reduced-motion: reduce) { #xa-button, #xa-button.live, #xa-button i { animation: none; transition: none } }`
  document.head.append(css)

  const button = document.createElement('button')
  button.id = 'xa-button'
  button.title = 'Talk to {{ASSISTANT}}'
  button.setAttribute('aria-label', '{{ASSISTANT}}, voice assistant')
  button.setAttribute('aria-expanded', 'false')
  button.innerHTML = '<span class="xa-sphere" aria-hidden="true"><i></i><i></i><i></i></span>'
  const panel = document.createElement('div')
  panel.id = 'xa-panel'
  panel.hidden = true
  document.body.append(panel, button)

  const toggle = open => {
    if (open && !panel.firstChild) { // load the assistant on first open only
      const frame = document.createElement('iframe')
      frame.src = BASE + '?embed=1'
      frame.title = '{{ASSISTANT}}, voice assistant'
      frame.allow = 'microphone; autoplay'
      panel.append(frame)
    }
    panel.hidden = !open
    button.setAttribute('aria-expanded', String(open))
  }
  button.onclick = () => toggle(panel.hidden)
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && !panel.hidden) toggle(false) })
  // The assistant tells us when a call is live, so the button glows even while the panel is closed.
  window.addEventListener('message', e => {
    if (e.origin !== ORIGIN || !e.data?.assistant) return
    if (e.data.assistant === 'ready') sendToken() // the panel asks for the sign-in token when it loads
    else if (e.data.assistant === 'open') { if (/^\/pay\/\d+$/.test(e.data.path ?? '')) location.assign(e.data.path) } // "Pay now" after Xyra booked
    else button.classList.toggle('live', e.data.assistant === 'live')
  })

  // Only signed-in users see the button. X-Zone keeps the sign-in in localStorage ("xzone_auth": { token, user }).
  // Checked every second (sign-in/out in this tab) and on "storage" events (another tab). On sign-out the assistant is
  // unloaded: any call ends and the conversation is gone, so the next person on this computer cannot see it.
  const token = () => { try { return JSON.parse(localStorage.getItem('xzone_auth'))?.token ?? null } catch { return null } }
  const signedIn = () => !!token()
  // The panel needs the user's sign-in token: on the live server the X-Zone API only lets signed-in users use Xyra.
  let sentToken = null
  const sendToken = () => { const f = panel.querySelector('iframe'), t = token(); if (f && t) { f.contentWindow.postMessage({ xzoneToken: t }, ORIGIN); sentToken = t } }
  let shown = null
  const sync = () => {
    const now = signedIn()
    if (now && token() !== sentToken) sendToken() // signed in again or token renewed
    if (now === shown) return
    shown = now
    button.hidden = !now
    if (!now) { toggle(false); panel.replaceChildren(); button.classList.remove('live'); sentToken = null }
  }
  sync()
  setInterval(sync, 1000)
  window.addEventListener('storage', e => { if (e.key === 'xzone_auth' || e.key === null) sync() })
})()
