/* JellyNotify web client: bell, notification panel and popups. No external code. */
(function () {
  'use strict';
  if (window.__jellyNotify) { return; }
  window.__jellyNotify = {};

  // Changes arrive at once through a waiting request. This is only the safety net.
  var POLL_MS = 300000;
  var data = null;
  var userId = null;
  var bell = null;
  var popup = null;
  var panel = null;
  var tab = 'inbox';
  var dismissed = {};
  var known = null;

  function api() { return window.ApiClient; }

  function signedIn() {
    var client = api();
    return !!(client && client.accessToken && client.accessToken() && client.getCurrentUserId && client.getCurrentUserId());
  }

  function call(method, path, body) {
    var options = { type: method, url: api().getUrl('JellyNotify/' + path) };
    if (body) { options.data = JSON.stringify(body); options.contentType = 'application/json'; }
    if (method === 'GET' || path === 'Me/Wishes' && method === 'POST') { options.dataType = 'json'; }
    return api().ajax(options);
  }

  function el(tag, className, text) {
    var node = document.createElement(tag);
    if (className) { node.className = className; }
    if (text !== undefined && text !== null) { node.textContent = text; }
    return node;
  }

  function button(className, text, onClick) {
    var node = el('button', className, text);
    node.type = 'button';
    node.addEventListener('click', onClick);
    return node;
  }

  function drawing(className, d) {
    var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    if (className) { svg.setAttribute('class', className); }
    var path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    path.setAttribute('d', d);
    svg.appendChild(path);
    return svg;
  }

  /** A drawn cross: unlike a letter it is in the middle of its button in every font. */
  function crossButton(className, label, onClick) {
    var node = button(className, null, onClick);
    node.setAttribute('aria-label', label);
    node.appendChild(drawing('jn-cross', 'M6 6l12 12M18 6L6 18'));
    return node;
  }

  function dress(node, chosen) {
    var look = chosen || (data && data.appearance) || {};
    node.classList.add('jn');
    node.setAttribute('data-theme', look.theme || 'amoled');
    if (look.accent) {
      node.style.setProperty('--jn-accent', look.accent);
      node.style.setProperty('--jn-accent-2', look.accent);
      var value = parseInt(look.accent.slice(1), 16);
      var light = ((value >> 16) * 299 + ((value >> 8) & 255) * 587 + (value & 255) * 114) / 1000 > 150;
      node.style.setProperty('--jn-on-accent', light ? '#000' : '#fff');
    }
    return node;
  }

  function image(item, type, height) {
    var img = el('img', type === 'Primary' ? 'jn-thumb' : 'jn-art');
    img.alt = '';
    img.src = api().getUrl('Items/' + item + '/Images/' + type, { maxHeight: height, quality: 90 });
    img.addEventListener('error', function () {
      if (type !== 'Primary' && !img.dataset.fallback) {
        img.dataset.fallback = '1';
        img.src = api().getUrl('Items/' + item + '/Images/Primary', { maxHeight: height * 2, quality: 90 });
      } else {
        img.remove();
      }
    });
    return img;
  }

  /* ---------- language ---------- */

  var DE = {
    'Your wish came true': 'Dein Wunsch ist da', 'Request declined': 'Wunsch abgelehnt', 'Message': 'Nachricht',
    'Watch now': 'Jetzt ansehen', 'Later': 'Später', 'Got it': 'Alles klar', 'Dismiss all': 'Alle schließen', '+{0} more': '+{0} weitere', 'Close': 'Schließen',
    'Notifications': 'Mitteilungen', 'Wishlist': 'Wunschliste', 'Appearance': 'Aussehen', '{0} new notifications': '{0} neue Mitteilungen', 'New: {0}': 'Neu: {0}',
    'All caught up': 'Alles gelesen', 'You will be told here as soon as a request is ready.': 'Sobald ein Wunsch verfügbar ist, erfährst du es hier.',
    'Mark all as read': 'Alle gelesen', 'Clear': 'Leeren', 'Remove': 'Entfernen', 'Today': 'Heute', 'Yesterday': 'Gestern', 'Earlier': 'Früher', 'just now': 'gerade eben',
    'Title': 'Titel', 'Type': 'Art', 'Year (optional)': 'Jahr (optional)', 'Note (optional)': 'Notiz (optional)', 'Add wish': 'Wunsch hinzufügen',
    'Movie': 'Film', 'Series': 'Serie', 'Music': 'Musik', 'Book': 'Buch', 'open': 'offen', 'fulfilled': 'erfüllt', 'declined': 'abgelehnt',
    'Your wishlist is empty': 'Deine Wunschliste ist leer', 'What would you like to watch next?': 'Was möchtest du als Nächstes sehen?',
    'That did not work. Please try again.': 'Das hat nicht geklappt. Bitte versuche es noch einmal.',
    'Please enter a title.': 'Bitte gib einen Titel ein.', 'Good news: this is already in the library.': 'Gute Nachricht: Das ist schon in der Bibliothek.',
    'That is already on your wishlist.': 'Das steht schon auf deiner Wunschliste.', 'Added to your wishlist.': 'Zur Wunschliste hinzugefügt.',
    'Show popups when something is ready': 'Popups zeigen, wenn etwas verfügbar ist', 'The look is set by your server administrator.': 'Das Aussehen legt die Serververwaltung fest.',
    'Theme': 'Farbwelt', 'Popup style': 'Popup-Stil', 'Own accent color': 'Eigene Akzentfarbe', 'Use the theme color': 'Farbe der Farbwelt verwenden', 'Preview popup': 'Popup ansehen',
    'Example title': 'Beispieltitel', 'This is how your popups look.': 'So sehen deine Popups aus.',
    'spotlight': 'Rampenlicht', 'island': 'Insel', 'toast': 'Karte', 'banner': 'Banner', 'sheet': 'Leiste',
    'cinema': 'Kino', 'daylight': 'Tageslicht', 'midnight': 'Mitternacht', 'sunset': 'Abendrot', 'forest': 'Wald'
  };
  // The sentences the server stores.
  [['movie', 'Der gewünschte Film', 'Film'], ['series', 'Die gewünschte Serie', 'Serie'], ['music', 'Die gewünschte Musik', 'Musik'], ['book', 'Das gewünschte Buch', 'Buch'], ['title', 'Der gewünschte Titel', 'Titel']].forEach(function (w) {
    DE['The ' + w[0] + ' you requested is ready to watch.'] = w[1] + ' ist jetzt verfügbar.';
    DE['The ' + w[0] + ' you requested has been added.'] = w[1] + ' wurde hinzugefügt.';
    DE['Your request for this ' + w[0] + ' was declined.'] = 'Dein Wunsch (' + w[2] + ') wurde abgelehnt.';
  });

  function language() {
    return /^de/i.test(document.documentElement.lang || navigator.language || '') ? 'de' : 'en';
  }

  function t(text) {
    var values = Array.prototype.slice.call(arguments, 1);
    if (language() === 'de') {
      var limit = /^You have reached the limit of (\d+) open wishes\.$/.exec(text);
      if (limit) { return 'Mehr als ' + limit[1] + ' offene Wünsche sind nicht möglich.'; }
      text = Object.prototype.hasOwnProperty.call(DE, text) ? DE[text] : text;
    }
    return text.replace(/\{(\d)\}/g, function (all, i) { return i < values.length ? values[i] : all; });
  }

  function when(value) {
    var seconds = (Date.now() - new Date(value).getTime()) / 1000;
    var format = new Intl.RelativeTimeFormat(language(), { numeric: 'auto', style: 'short' });
    if (seconds < 60) { return t('just now'); }
    if (seconds < 3600) { return format.format(-Math.floor(seconds / 60), 'minute'); }
    if (seconds < 86400) { return format.format(-Math.floor(seconds / 3600), 'hour'); }
    return new Date(value).toLocaleDateString(language(), { day: 'numeric', month: 'short' });
  }

  function day(value) {
    var start = new Date();
    start.setHours(0, 0, 0, 0);
    var at = new Date(value);
    if (at >= start) { return t('Today'); }
    start.setDate(start.getDate() - 1);
    return at >= start ? t('Yesterday') : t('Earlier');
  }

  function heading(note) {
    return t(note.kind === 'available' ? 'Your wish came true' : note.kind === 'declined' ? 'Request declined' : 'Message');
  }

  /* ---------- keyboard ---------- */

  /** Keeps Tab inside an open dialog. */
  function keepFocus(node, event) {
    if (event.key !== 'Tab') { return; }
    var stops = Array.prototype.filter.call(node.querySelectorAll('button, input, select, a[href]'), function (n) { return !n.disabled && n.offsetParent !== null; });
    if (!stops.length) { return; }
    var first = stops[0];
    var last = stops[stops.length - 1];
    if (!node.contains(document.activeElement)) { event.preventDefault(); first.focus(); return; }
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
    if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
  }

  function openItem(itemId) {
    closePanel();
    var target = '#/details?id=' + itemId + '&serverId=' + api().serverId();
    if (window.Emby && window.Emby.Page && window.Emby.Page.show) {
      window.Emby.Page.show(target.slice(1));
    } else {
      window.location.hash = target;
    }
  }

  function markRead(ids) {
    if (!ids.length || !data) { return; }
    ids.forEach(function (id) { dismissed[id] = true; });
    data.notifications.forEach(function (n) { if (ids.indexOf(n.id) !== -1) { n.read = true; } });
    updateBadge();
    call('POST', 'Me/Read', { ids: ids }).catch(function () {});
  }

  function unread() {
    return data ? data.notifications.filter(function (n) { return !n.read && !dismissed[n.id]; }) : [];
  }

  /* ---------- popup ---------- */

  function busy() {
    // Only the page itself, not what somebody searches for.
    var route = window.location.hash.split('?')[0];
    return /#!?\/video/.test(route) || /login|selectserver|wizard/.test(route) || !!document.querySelector('.videoPlayerContainer');
  }

  /** What is still fading out makes room for what opens now. */
  function sweep() {
    Array.prototype.forEach.call(document.querySelectorAll('.jn-leaving'), function (n) { n.remove(); });
  }

  function closePopup() {
    if (!popup) { return; }
    var old = popup;
    popup = null;
    document.removeEventListener('keydown', old.onKey, true);
    old.node.classList.add('jn-leaving');
    window.setTimeout(function () { old.node.remove(); }, 220);
    if (old.node.contains(document.activeElement) && old.focus && old.focus.isConnected) { old.focus.focus(); }
  }

  function sparkle(card) {
    var box = el('div', 'jn-sparkles');
    box.setAttribute('aria-hidden', 'true');
    for (var i = 0; i < 26; i++) {
      var bit = el('i');
      var angle = Math.random() * Math.PI * 2;
      var far = 90 + Math.random() * 190;
      bit.style.setProperty('--x', Math.round(Math.cos(angle) * far) + 'px');
      bit.style.setProperty('--y', Math.round(Math.sin(angle) * far * 0.8 - 40) + 'px');
      bit.style.setProperty('--r', Math.round(Math.random() * 540 - 270) + 'deg');
      bit.style.animationDelay = (0.12 + Math.random() * 0.18) + 's';
      if (i % 3 === 0) { bit.className = 'jn-round'; }
      box.appendChild(bit);
    }
    card.appendChild(box);
  }

  /** Sideways, and downwards for the sheet. */
  function swipeable(card, content, layout, done) {
    var from = null;
    card.addEventListener('touchstart', function (e) { from = e.touches.length === 1 ? e.touches[0] : null; }, { passive: true });
    card.addEventListener('touchmove', function (e) {
      if (!from) { return; }
      var x = e.touches[0].clientX - from.clientX;
      if (Math.abs(x) > 12) { card.style.transform = 'translateX(' + x + 'px)'; card.style.opacity = String(Math.max(0.2, 1 - Math.abs(x) / 320)); }
    }, { passive: true });
    card.addEventListener('touchend', function (e) {
      if (!from) { return; }
      var x = e.changedTouches[0].clientX - from.clientX;
      var y = e.changedTouches[0].clientY - from.clientY;
      from = null;
      if (Math.abs(x) > 110) {
        card.style.setProperty('--jn-exit', 'translateX(' + (x > 0 ? 110 : -110) + '%)');
        done();
        return;
      }
      if (layout === 'sheet' && y > 110 && content.scrollTop === 0) { done(); return; }
      card.style.transform = '';
      card.style.opacity = '';
    });
    card.addEventListener('touchcancel', function () { from = null; card.style.transform = ''; card.style.opacity = ''; });
  }

  /** Builds a popup. actions: done, open, all (optional), more. */
  function build(note, look, actions) {
    var layout = look.layout;
    var root = dress(el('div', 'jn-pop'), look);
    root.setAttribute('data-layout', layout);
    root.setAttribute('data-kind', note.kind);
    var card = el('div', 'jn-card');
    card.setAttribute('role', layout === 'spotlight' ? 'dialog' : 'status');
    card.setAttribute('aria-label', heading(note) + ': ' + note.title);
    if (layout === 'spotlight') { card.setAttribute('aria-modal', 'true'); }

    // The content scrolls if it must; the cross and the confetti stay outside of it.
    var content = el('div', 'jn-content');
    var overArt = note.itemId && /spotlight|toast|sheet/.test(layout);
    var x = crossButton('jn-x' + (overArt ? ' jn-x--art' : ''), t('Close'), actions.done);
    if (note.itemId) {
      var art = el('div', 'jn-hero');
      art.appendChild(image(note.itemId, 'Backdrop/0', 520));
      content.appendChild(art);
    }

    var body = el('div', 'jn-body');
    if (note.itemId) {
      var poster = image(note.itemId, 'Primary', 300);
      poster.className = 'jn-poster';
      body.appendChild(poster);
    } else {
      body.appendChild(el('span', 'jn-mark', note.kind === 'available' ? '\u2605' : note.kind === 'declined' ? '\u2212' : '\u2709\ufe0e'));
    }
    var words = el('div', 'jn-words');
    var kicker = el('p', 'jn-kicker', heading(note));
    if (actions.more) { kicker.appendChild(el('span', 'jn-count', t('+{0} more', actions.more))); }
    words.appendChild(kicker);
    words.appendChild(el('h2', 'jn-title', note.title));
    words.appendChild(el('p', 'jn-text', t(note.text)));
    body.appendChild(words);
    var row = el('div', 'jn-actions');
    if (note.itemId) { row.appendChild(button('jn-btn jn-btn--primary', '\u25b6\ufe0e ' + t('Watch now'), actions.open)); }
    row.appendChild(button('jn-btn' + (note.itemId ? '' : ' jn-btn--primary'), t(note.itemId ? 'Later' : 'Got it'), actions.done));
    if (actions.more) { row.appendChild(button('jn-btn jn-btn--link', t('Dismiss all'), actions.all)); }
    body.appendChild(row);
    content.appendChild(body);
    card.appendChild(content);
    card.appendChild(x);
    if (note.kind === 'available') { sparkle(card); }
    if (layout !== 'spotlight') { swipeable(card, content, layout, actions.done); }
    root.appendChild(card);
    return root;
  }

  function show(note, look, actions) {
    var done = actions.done;
    sweep();
    var root = build(note, look, actions);
    popup = {
      node: root,
      id: note.id,
      focus: document.activeElement,
      onKey: function (event) {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); done(); }
        if (look.layout === 'spotlight') { keepFocus(root, event); }
      }
    };
    document.addEventListener('keydown', popup.onKey, true);
    document.body.appendChild(root);
    if (look.layout === 'spotlight') { root.querySelector('.jn-btn--primary').focus({ preventScroll: true }); }
  }

  function showNext() {
    if (popup || panel || !data || !data.appearance.popups || busy()) { return; }
    var queue = unread();
    if (!queue.length) { return; }
    var note = queue[queue.length - 1];
    function done() {
      closePopup();
      markRead([note.id]);
      window.setTimeout(showNext, 350);
    }

    show(note, data.appearance, {
      more: queue.length - 1,
      done: done,
      open: function () { closePopup(); markRead([note.id]); openItem(note.itemId); },
      all: function () {
        closePopup();
        markRead(queue.map(function (n) { return n.id; }));
      }
    });
  }

  function sample() {
    var recent = data ? data.notifications.filter(function (n) { return n.itemId; })[0] : null;
    return {
      id: 'preview', kind: 'available', created: new Date().toISOString(), read: false,
      title: recent ? recent.title : t('Example title'), text: 'This is how your popups look.', itemId: recent ? recent.itemId : null
    };
  }

  function preview(look) {
    closePopup();
    var note = sample();
    show(note, look, { more: 0, done: closePopup, open: function () { closePopup(); openItem(note.itemId); } });
  }

  // For the settings page of the plugin.
  window.__jellyNotify.preview = preview;
  window.__jellyNotify.card = function (look) {
    var nothing = function () {};
    var node = build(sample(), look, { more: 0, done: nothing, open: nothing });
    node.setAttribute('inert', '');
    return node;
  };

  /* ---------- panel ---------- */

  function closePanel() {
    if (!panel) { return; }
    var old = panel;
    panel = null;
    document.removeEventListener('keydown', old.onKey, true);
    [old.scrim, old.node].forEach(function (n) { n.classList.add('jn-leaving'); });
    window.setTimeout(function () { old.scrim.remove(); old.node.remove(); }, 200);
    if (bell) { bell.focus(); }
  }

  function openPanel() {
    if (panel) { closePanel(); return; }
    closePopup();
    draft.answer = null;
    sweep();
    var scrim = dress(el('div', 'jn-scrim'));
    scrim.addEventListener('click', closePanel);
    var node = el('aside', 'jn-panel');
    node.setAttribute('role', 'dialog');
    node.setAttribute('aria-modal', 'true');
    node.setAttribute('aria-label', t('Notifications'));
    panel = {
      node: node,
      scrim: scrim,
      onKey: function (event) {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closePanel(); }
        keepFocus(node, event);
      }
    };
    document.addEventListener('keydown', panel.onKey, true);
    document.body.appendChild(scrim);
    document.body.appendChild(node);
    render();
    var first = node.querySelector('.jn-tab[aria-selected="true"]');
    if (first) { first.focus(); }
    refresh();
  }

  function render() {
    if (!panel || !data) { return; }
    var node = panel.node;
    var before = node.querySelector('.jn-scroll');
    var place = before && node.getAttribute('data-tab') === tab ? before.scrollTop : 0;
    var focused = node.contains(document.activeElement) ? document.activeElement.getAttribute('data-key') : null;
    var typing = node.contains(document.activeElement) && /INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName);
    if (typing) { return; }
    node.removeAttribute('style');
    dress(node);
    dress(panel.scrim);
    node.textContent = '';

    var head = el('div', 'jn-head');
    head.appendChild(crossButton('jn-x', t('Close'), closePanel));
    head.appendChild(el('h2', null, t('Notifications')));
    var tabs = el('div', 'jn-tabs');
    tabs.setAttribute('role', 'tablist');
    var names = [['inbox', t('Notifications')]];
    if (data.wishes) { names.push(['wishes', t('Wishlist')]); }
    names.push(['look', t('Appearance')]);
    if (tab === 'wishes' && !data.wishes) { tab = 'inbox'; }
    names.forEach(function (entry) {
      var item = button('jn-tab', entry[1], function () { tab = entry[0]; render(); });
      item.setAttribute('role', 'tab');
      item.setAttribute('data-key', 'tab-' + entry[0]);
      if (entry[0] === 'inbox' && unread().length) { item.appendChild(el('span', 'jn-pill', unread().length)); }
      item.setAttribute('aria-selected', String(tab === entry[0]));
      tabs.appendChild(item);
    });
    head.appendChild(tabs);
    node.appendChild(head);

    var scroll = el('div', 'jn-scroll');
    ({ inbox: renderInbox, wishes: renderWishes, look: renderAppearance })[tab](scroll);
    node.appendChild(scroll);
    node.classList.toggle('jn-still', node.getAttribute('data-tab') === tab);
    node.setAttribute('data-tab', tab);
    scroll.scrollTop = place;
    if (focused) {
      var same = node.querySelector('[data-key="' + focused + '"]');
      (same || node.querySelector('.jn-tab[aria-selected="true"]')).focus({ preventScroll: true });
    }
  }

  function empty(parent, title, text) {
    var box = el('div', 'jn-empty');
    box.appendChild(icon());
    box.appendChild(el('h3', null, title));
    box.appendChild(el('p', null, text));
    parent.appendChild(box);
  }

  function renderInbox(parent) {
    if (!data.notifications.length) {
      empty(parent, t('All caught up'), t('You will be told here as soon as a request is ready.'));
      return;
    }
    var bar = el('div', 'jn-actions');
    bar.className = 'jn-actions jn-bar';
    bar.appendChild(button('jn-btn jn-btn--link', t('Mark all as read'), function () {
      markRead(unread().map(function (n) { return n.id; }));
      render();
    }));
    bar.appendChild(button('jn-btn jn-btn--link', t('Clear'), function () {
      data.notifications = [];
      updateBadge();
      render();
      call('DELETE', 'Me/Notifications').catch(refresh);
    }));
    parent.appendChild(bar);
    var group = null;
    data.notifications.forEach(function (note, index) {
      if (day(note.created) !== group) {
        group = day(note.created);
        parent.appendChild(el('h3', 'jn-day', group));
      }
      var holder = el('div', 'jn-item');
      holder.style.setProperty('--i', Math.min(index, 10));
      var row = button('jn-row', null, function () {
        markRead([note.id]);
        if (note.itemId) { openItem(note.itemId); } else { render(); }
      });
      row.setAttribute('data-key', 'note-' + note.id);
      row.setAttribute('data-kind', note.kind);
      if (note.itemId) { row.appendChild(image(note.itemId, 'Primary', 160)); }
      var main = el('span', 'jn-row-main');
      main.appendChild(el('span', 'jn-row-title', note.title));
      main.appendChild(el('span', 'jn-row-sub', t(note.text)));
      main.appendChild(el('span', 'jn-row-sub', heading(note) + ' \u00b7 ' + when(note.created)));
      row.appendChild(main);
      if (!note.read && !dismissed[note.id]) { row.classList.add('jn-new'); row.appendChild(el('span', 'jn-dot')); }
      holder.appendChild(row);
      var remove = crossButton('jn-remove', t('Remove') + ': ' + note.title, function () {
        data.notifications = data.notifications.filter(function (n) { return n.id !== note.id; });
        updateBadge();
        render();
        call('DELETE', 'Me/Notifications/' + note.id).catch(refresh);
      });
      holder.appendChild(remove);
      parent.appendChild(holder);
    });
  }

  function field(label, control) {
    var wrap = el('label', 'jn-field', label);
    wrap.appendChild(control);
    return wrap;
  }

  /** The wish somebody is typing. It outlives a redraw of the panel. */
  var draft = {};

  function renderWishes(parent) {
    var form = el('form');
    var title = el('input');
    title.type = 'text';
    title.required = true;
    title.maxLength = 150;
    var type = el('select');
    [['movie', 'Movie'], ['series', 'Series'], ['music', 'Music'], ['book', 'Book']].forEach(function (entry) {
      var option = el('option', null, t(entry[1]));
      option.value = entry[0];
      type.appendChild(option);
    });
    var year = el('input');
    year.type = 'number';
    year.min = 1870;
    year.max = 2200;
    var extra = el('input');
    extra.type = 'text';
    extra.maxLength = 300;
    var inputs = { title: title, mediaType: type, year: year, note: extra };
    Object.keys(inputs).forEach(function (name) {
      if (draft[name]) { inputs[name].value = draft[name]; }
      inputs[name].addEventListener('input', function () { draft[name] = inputs[name].value; });
    });
    form.appendChild(field(t('Title'), title));
    form.appendChild(field(t('Type'), type));
    form.appendChild(field(t('Year (optional)'), year));
    form.appendChild(field(t('Note (optional)'), extra));
    var submit = el('button', 'jn-btn jn-btn--primary', t('Add wish'));
    submit.type = 'submit';
    form.appendChild(submit);
    var result = el('p', 'jn-note', draft.answer ? t(draft.answer) : null);
    result.setAttribute('role', 'status');
    form.appendChild(result);
    form.addEventListener('submit', function (event) {
      event.preventDefault();
      submit.disabled = true;
      function answered(text) {
        submit.disabled = false;
        draft.answer = text;
        result.textContent = t(text);
      }
      call('POST', 'Me/Wishes', { title: title.value, mediaType: type.value, year: year.value ? Number(year.value) : null, note: extra.value }).then(function (answer) {
        if (answer.ok) { draft = { mediaType: draft.mediaType }; }
        answered(answer.message);
        if (answer.ok) {
          document.activeElement.blur();
          refresh();
        }
      }, function () { answered('That did not work. Please try again.'); });
    });
    parent.appendChild(form);

    if (!data.wishes.length) { empty(parent, t('Your wishlist is empty'), t('What would you like to watch next?')); }
    data.wishes.forEach(function (wish) {
      var row = el('div', 'jn-row');
      var main = el('span', 'jn-row-main');
      main.appendChild(el('span', 'jn-row-title', wish.title + (wish.year ? ' (' + wish.year + ')' : '')));
      main.appendChild(el('span', 'jn-row-sub', t(wish.mediaType.charAt(0).toUpperCase() + wish.mediaType.slice(1)) + ' \u00b7 ' + when(wish.created)));
      main.appendChild(el('span', 'jn-status jn-status--' + wish.status, t(wish.status)));
      row.appendChild(main);
      row.appendChild(button('jn-btn jn-btn--link', t('Remove'), function () {
        data.wishes = data.wishes.filter(function (w) { return w.id !== wish.id; });
        render();
        call('DELETE', 'Me/Wishes/' + wish.id).catch(refresh);
      }));
      parent.appendChild(row);
    });
  }

  function savePreferences() {
    var look = data.appearance;
    // Only what this user picked: whoever keeps the default follows it when it changes.
    call('POST', 'Me/Preferences', { theme: look.ownTheme || null, layout: look.ownLayout || null, accent: look.accent || null, popups: look.popups }).catch(function () {});
  }

  function choices(parent, label, values, current, decorate, pick) {
    parent.appendChild(el('h3', null, label));
    var grid = el('div', 'jn-choices');
    values.forEach(function (value) {
      var choice = button('jn-choice', null, function () { pick(value); savePreferences(); render(); });
      decorate(choice, value);
      choice.appendChild(document.createTextNode(value === 'amoled' ? 'AMOLED' : t(value)));
      choice.setAttribute('data-value', value);
      choice.setAttribute('data-key', label + value);
      choice.setAttribute('aria-pressed', String(value === current));
      grid.appendChild(choice);
    });
    parent.appendChild(grid);
  }

  function renderAppearance(parent) {
    var look = data.appearance;
    var popups = el('input');
    popups.type = 'checkbox';
    popups.checked = look.popups;
    popups.addEventListener('change', function () { look.popups = popups.checked; popups.blur(); savePreferences(); });
    var label = el('label', 'jn-field');
    label.appendChild(popups);
    label.appendChild(document.createTextNode(' ' + t('Show popups when something is ready')));
    parent.appendChild(label);

    if (!look.customizable) {
      parent.appendChild(el('p', 'jn-note', t('The look is set by your server administrator.')));
      return;
    }

    choices(parent, t('Theme'), look.themes, look.theme, function (choice, value) {
      choice.classList.add('jn');
      choice.setAttribute('data-theme', value);
      choice.appendChild(el('span', 'jn-swatch'));
    }, function (value) { look.theme = look.ownTheme = value; look.accent = null; });
    choices(parent, t('Popup style'), look.layouts, look.layout, function (choice, value) {
      var screen = el('span', 'jn-screen');
      screen.setAttribute('data-layout', value);
      screen.appendChild(el('i'));
      choice.appendChild(screen);
    }, function (value) { look.layout = look.ownLayout = value; });

    var color = el('input');
    color.type = 'color';
    color.value = look.accent || window.getComputedStyle(panel.node).getPropertyValue('--jn-accent').trim() || '#ffffff';
    color.addEventListener('change', function () { look.accent = color.value; color.blur(); savePreferences(); render(); });
    parent.appendChild(field(t('Own accent color') + ' ', color));
    if (look.accent) {
      parent.appendChild(button('jn-btn jn-btn--link', t('Use the theme color'), function () { look.accent = null; savePreferences(); render(); }));
    }
    parent.appendChild(button('jn-btn jn-btn--primary', t('Preview popup'), function () {
      closePanel();
      preview(look);
    }));
  }

  /* ---------- bell and polling ---------- */

  function icon() {
    return drawing('', 'M12 22a2 2 0 0 0 2-2h-4a2 2 0 0 0 2 2zm6-6v-5c0-3.070-1.630-5.640-4.500-6.320V4a1.500 1.500 0 0 0-3 0v.680C7.640 5.360 6 7.920 6 11v5l-2 2v1h16v-1l-2-2z');
  }

  function createBell() {
    var node = el('button', 'headerButton headerButtonRight paper-icon-button-light jn-bell');
    node.type = 'button';
    node.title = t('Notifications');
    node.appendChild(icon());
    var badge = el('span', 'jn-bell-badge');
    badge.hidden = true;
    node.appendChild(badge);
    node.addEventListener('click', openPanel);
    return node;
  }

  function visible(node) { return !!(node && node.offsetParent !== null); }

  function placeBell() {
    if (!signedIn() || !data) { if (bell) { bell.remove(); } return; }
    if (!bell) { bell = createBell(); updateBadge(); }
    var header = document.querySelector('.skinHeader .headerRight');
    // Newer layouts and the dashboard draw their own toolbar.
    var toolbar = document.querySelector('header.MuiAppBar-root .MuiToolbar-root');
    var host = visible(header) ? header : visible(toolbar) ? toolbar : null;
    var floating = !host;
    var login = busy();
    if (login) { bell.remove(); return; }
    if (floating) { host = document.body; }
    if (bell.parentNode !== host) {
      bell.classList.toggle('jn-bell--floating', floating);
      if (host === header) {
        host.insertBefore(bell, host.querySelector('.headerUserButton'));
      } else if (host === toolbar) {
        host.insertBefore(bell, host.lastElementChild);
      } else {
        host.appendChild(bell);
      }
    }
  }

  function updateBadge() {
    if (!bell) { return; }
    var count = unread().length;
    var badge = bell.querySelector('.jn-bell-badge');
    badge.textContent = count > 99 ? '99+' : String(count);
    badge.hidden = count === 0;
    bell.setAttribute('aria-label', count ? t('{0} new notifications', count) : t('Notifications'));
  }

  function reset() {
    closePopup();
    closePanel();
    if (bell) { bell.remove(); bell = null; }
    data = null;
    dismissed = {};
    known = null;
    draft = {};
    failures = 0;
    window.clearTimeout(retryTimer);
    retryTimer = null;
    stopListening();
  }

  var loading = false;
  var again = false;
  var waiting = null;
  var failures = 0;
  var retryTimer = null;

  /** After an error, for example while the server restarts: later and later, but it never gives up. */
  function retry() {
    if (retryTimer) { return; }
    failures++;
    retryTimer = window.setTimeout(function () { retryTimer = null; refresh(); }, Math.min(60000, 2000 * Math.pow(2, failures)));
  }

  /** For screen readers, and a swing of the bell, when something new arrives. */
  function announce() {
    var fresh = unread().filter(function (n) { return known && !known[n.id]; });
    known = {};
    data.notifications.forEach(function (n) { known[n.id] = true; });
    if (!fresh.length || !bell) { return; }
    bell.classList.remove('jn-ring');
    void bell.offsetWidth;
    bell.classList.add('jn-ring');
    var live = document.getElementById('jn-live');
    if (!live) {
      live = el('div', 'jn-hidden');
      live.id = 'jn-live';
      live.setAttribute('aria-live', 'polite');
      document.body.appendChild(live);
    }
    live.textContent = t('New: {0}', fresh[0].title);
  }

  function stopListening() {
    if (waiting) { waiting.abort(); waiting = null; }
  }

  /** One request that the server answers as soon as something changes for this user. */
  function listen() {
    if (waiting || document.hidden || !data || !signedIn()) { return; }
    var mine = waiting = new AbortController();
    fetch(api().getUrl('JellyNotify/Me/Changes', { since: data.revision }), {
      headers: { Authorization: 'MediaBrowser Token="' + api().accessToken() + '"' }, cache: 'no-store', signal: mine.signal
    }).then(function (answer) {
      if (!answer.ok) { throw new Error(String(answer.status)); }
      return answer.json();
    }).then(function (answer) {
      if (waiting !== mine) { return; }
      waiting = null;
      failures = 0;
      if (data && answer.revision !== data.revision) { refresh(); } else { listen(); }
    }).catch(function () {
      if (waiting !== mine) { return; }
      waiting = null;
      retry();
    });
  }

  function refresh() {
    if (!signedIn()) { if (userId) { userId = null; reset(); } return; }
    if (api().getCurrentUserId() !== userId) {
      reset();
      userId = api().getCurrentUserId();
    }
    if (loading) { again = true; return; }
    loading = true;
    var asked = userId;
    call('GET', 'Me').then(function (result) {
      loading = false;
      if (asked !== userId) { refresh(); return; }
      data = result;
      data.notifications.forEach(function (n) { if (dismissed[n.id]) { n.read = true; } });
      placeBell();
      updateBadge();
      announce();
      render();
      if (popup && !unread().some(function (n) { return n.id === popup.id; }) && popup.id !== 'preview') { closePopup(); }
      showNext();
      if (again) { again = false; refresh(); return; }
      listen();
    }, function () {
      loading = false;
      again = false;
      if (asked !== userId) { refresh(); } else { retry(); }
    });
  }

  function start() {
    var style = el('link');
    style.rel = 'stylesheet';
    var script = document.querySelector('script[src*="JellyNotify/client.js"]');
    style.href = script ? script.src.replace('client.js', 'client.css') : '../JellyNotify/client.css';
    document.head.appendChild(style);

    window.setInterval(function () { if (!document.hidden) { refresh(); } }, POLL_MS);
    window.setInterval(function () {
      if (!signedIn()) { if (userId) { refresh(); } return; }
      if (api().getCurrentUserId() !== userId || (!data && !retryTimer)) { refresh(); return; }
      placeBell();
      if (popup && busy()) { closePopup(); }
    }, 1500);
    window.addEventListener('hashchange', function () { closePanel(); window.setTimeout(function () { placeBell(); showNext(); }, 800); });
    document.addEventListener('visibilitychange', function () { if (document.hidden) { stopListening(); } else { refresh(); } });
    window.addEventListener('online', refresh);
  }

  start();
})();
