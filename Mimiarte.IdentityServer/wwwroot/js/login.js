// Pages du compte Mimiarte : afficher / masquer le mot de passe, règles du mot de passe,
// et aperçu en direct depuis l'éditeur d'images de l'admin (?apercu=1).
(function () {
  'use strict';

  // --- Afficher / masquer un mot de passe (un bouton par champ : data-toggle-password="id du champ")
  document.querySelectorAll('[data-toggle-password]').forEach(function (toggle) {
    var input = document.getElementById(toggle.getAttribute('data-toggle-password'));
    if (!input) return;
    toggle.addEventListener('click', function () {
      var show = input.type === 'password';
      input.type = show ? 'text' : 'password';
      toggle.setAttribute('aria-pressed', String(show));
      // Libellés traduits fournis par la page (_PasswordInput.cshtml : data-label-show / data-label-hide)
      var label = toggle.getAttribute(show ? 'data-label-hide' : 'data-label-show');
      if (label) toggle.setAttribute('aria-label', label);
      input.focus();
    });
  });

  // --- Règles du mot de passe cochées pendant la saisie (mêmes règles que le serveur)
  var RULES = {
    length: function (v) { return v.length >= 12; },
    digit: function (v) { return /\p{Nd}/u.test(v); },
    lower: function (v) { return /\p{Ll}/u.test(v); },
    special: function (v) { return /[^\p{L}\p{Nd}]/u.test(v); }   // une lettre accentuée compte comme une lettre
  };
  // Les règles sont CACHÉES tant que tout va bien : elles n'apparaissent (seulement celles qui manquent) que si le mot de
  // passe saisi ne les respecte pas — en quittant le champ, en validant le formulaire, ou si le serveur l'a refusé.
  document.querySelectorAll('[data-password-rules]').forEach(function (list) {
    var input = document.getElementById(list.getAttribute('data-password-rules'));
    if (!input) return;
    var serverError = input.getAttribute('aria-invalid') === 'true' || input.classList.contains('input-validation-error');
    var revealed = serverError;
    var allOk = function () {
      return Array.prototype.every.call(list.querySelectorAll('[data-rule]'), function (li) {
        var rule = RULES[li.getAttribute('data-rule')];
        return !rule || rule(input.value);
      });
    };
    var update = function () {
      list.querySelectorAll('[data-rule]').forEach(function (li) {
        var rule = RULES[li.getAttribute('data-rule')];
        li.classList.toggle('is-ok', Boolean(rule && rule(input.value)));
      });
      var show = revealed && !allOk();
      list.classList.toggle('is-collapsed', !show);
      list.classList.toggle('is-alert', show);
      list.setAttribute('aria-hidden', show ? 'false' : 'true');
    };
    input.setAttribute('aria-describedby', ((input.getAttribute('aria-describedby') || '') + ' ' + list.id).trim());
    list.setAttribute('role', 'status');
    input.addEventListener('input', update);
    input.addEventListener('blur', function () { if (input.value) { revealed = true; update(); } });
    var form = input.form;
    if (form) {
      form.addEventListener('submit', function (e) {
        // « S'inscrire / Continuer avec Google » (formnovalidate) : aucun mot de passe à choisir, on laisse partir.
        if (e.submitter && e.submitter.hasAttribute('formnovalidate')) return;
        if (!allOk()) { revealed = true; update(); e.preventDefault(); input.focus(); }
      });
    }
    update();
  });

  // --- Aperçu de l'admin : reçoit l'image et le cadrage non enregistrés
  var cfg = document.getElementById('auth-preview');
  if (!cfg || window.parent === window) return;
  var allowed = [];
  try { allowed = JSON.parse(cfg.textContent) || []; } catch (e) { allowed = []; }
  var bg = document.getElementById('auth-bg');
  var img = document.getElementById('auth-bg-img');
  var objectUrl = null;

  var setFrame = function (prefix, f) {
    if (!f) return;
    bg.style.setProperty('--' + prefix + 'x', f.x + '%');
    bg.style.setProperty('--' + prefix + 'y', f.y + '%');
    bg.style.setProperty('--' + prefix + 'z', f.zoom);
  };

  window.addEventListener('message', function (e) {
    if (allowed.indexOf(e.origin) === -1 || !e.data || e.data.type !== 'mimiarte:preview') return;
    var o = (e.data.overrides || {})['home:login'];
    if (o) {
      // L'image non enregistrée arrive sous forme de fichier (les adresses blob: ne traversent pas les origines)
      if (o.blob) {
        if (objectUrl) URL.revokeObjectURL(objectUrl);
        objectUrl = URL.createObjectURL(o.blob);
        img.src = objectUrl;
      } else if (o.src && o.src.indexOf('blob:') !== 0) {
        img.src = o.src;
      }
      if (o.alt) img.alt = o.alt;
      if (o.framing) { setFrame('f', o.framing.desktop); setFrame('mf', o.framing.mobile); }
    }
    if (e.data.measure) {
      var box = document.querySelector(e.data.measure);
      if (box) {
        var r = box.getBoundingClientRect();
        if (r.width && r.height) e.source.postMessage({ type: 'mimiarte:preview-measure', width: r.width, height: r.height }, e.origin);
      }
    }
  });

  // Prévient l'éditeur que la page est prête (on ne connaît pas encore l'origine exacte : envoi à chaque origine autorisée)
  allowed.forEach(function (origin) {
    try { window.parent.postMessage({ type: 'mimiarte:preview-ready' }, origin); } catch (e) { /* origine différente : ignoré */ }
  });
})();
