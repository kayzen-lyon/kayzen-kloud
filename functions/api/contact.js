// Formulaire de contact du site Kayzen Kloud (Cloudflare Pages Function).
// Contrôles : origine, piège à robots (champ site_web), délai minimal, validation des champs.
// L'envoi passe par le Worker « kloud-contact » (liaison de service CONTACT), seul à détenir
// la liaison send_email : les Pages Functions ne la proposent pas.
const ORIGINS = ['https://kloud.kayzen-lyon.com'];
const MIN_MS = 3000;
const EMAIL_RE = /^[^\s@<>()",;:]+@[^\s@<>()",;:]+\.[a-z]{2,}$/i;

function reply(request, ok, status = ok ? 200 : 400) {
  if ((request.headers.get('Accept') || '').includes('application/json')) {
    return Response.json({ ok }, { status, headers: { 'Cache-Control': 'no-store' } });
  }
  return Response.redirect(new URL(ok ? '/merci' : '/envoi-impossible', request.url), 303);
}

export async function onRequestPost({ request, env }) {
  const origin = request.headers.get('Origin');
  if (!origin || !ORIGINS.includes(origin)) return reply(request, false, 403);
  let form;
  try { form = await request.formData(); } catch { return reply(request, false); }
  const get = (k) => String(form.get(k) ?? '').trim();

  // Robot : on répond comme si tout allait bien, sans rien envoyer.
  const t = Number(get('t'));
  if (get('site_web') !== '' || (t && Date.now() - t < MIN_MS)) return reply(request, true);

  const nom = get('nom').replace(/[\r\n]+/g, ' ').slice(0, 100);
  const email = get('email');
  const message = get('message');
  if (!EMAIL_RE.test(email) || email.length > 200) return reply(request, false);
  if (message.length < 10 || message.length > 5000) return reply(request, false);
  if (get('consentement') !== 'oui') return reply(request, false);

  try {
    const r = await env.CONTACT.fetch('https://kloud-contact.internal/send', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ nom, email, message }),
    });
    if (!r.ok) throw new Error(`kloud-contact ${r.status}`);
  } catch (err) {
    console.error('Envoi du formulaire impossible', err);
    return reply(request, false, 502);
  }
  return reply(request, true);
}

export function onRequest() {
  return new Response('Méthode non autorisée', { status: 405, headers: { Allow: 'POST' } });
}
