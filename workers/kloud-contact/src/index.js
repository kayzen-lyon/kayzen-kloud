// Worker privé « kloud-contact » : envoie le message du formulaire à contact@kayzen-lyon.fr.
// Appelé uniquement par la Pages Function du site (liaison de service) : pas de route publique.
export default {
  async fetch(request, env) {
    if (request.method !== 'POST') return new Response(null, { status: 405 });
    let data;
    try { data = await request.json(); } catch { return new Response(null, { status: 400 }); }
    const { nom = '', email = '', message = '' } = data;
    if (!email || !message) return new Response(null, { status: 400 });
    const text = `Message reçu depuis le formulaire de kloud.kayzen-lyon.com\n\nNom : ${nom || '(non indiqué)'}\nE-mail : ${email}\n\n${message}\n`;
    try {
      await env.EMAIL.send({
        from: { email: env.FROM_ADDRESS, name: 'Formulaire Kayzen Kloud' },
        to: env.TO_ADDRESS,
        replyTo: email,
        subject: `Kayzen Kloud : message de ${nom || email}`,
        text,
      });
    } catch (err) {
      console.error('send_email a échoué', err);
      return new Response(null, { status: 502 });
    }
    return new Response(null, { status: 204 });
  },
};
