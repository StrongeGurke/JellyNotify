/* JellyNotify web client: bell, notification panel and popups. No external code. */
(function () {
  'use strict';
  if (window.__jellyNotify) { return; }
  window.__jellyNotify = true;

  var POLL_MS = 30000;
  var data = null;
  var userId = null;
  var bell = null;
  var popup = null;
  var panel = null;
  var tab = 'inbox';
  var dismissed = {};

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

  function dress(node) {
    var look = (data && data.appearance) || {};
    node.classList.add('jn');
    node.setAttribute('data-theme', look.theme || 'midnight');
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

  function when(value) {
    var seconds = (Date.now() - new Date(value).getTime()) / 1000;
    if (seconds < 60) { return 'just now'; }
    if (seconds < 3600) { return Math.floor(seconds / 60) + ' min ago'; }
    if (seconds < 86400) { return Math.floor(seconds / 3600) + ' h ago'; }
    return new Date(value).toLocaleDateString('en', { day: 'numeric', month: 'short' });
  }

  function heading(note) {
    return note.kind === 'available' ? 'Your wish came true' : note.kind === 'declined' ? 'Request declined' : 'Message';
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
    if (!ids.length) { return; }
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
    var hash = window.location.hash;
    return /#!?\/video/.test(hash) || /login|selectserver|wizard/.test(hash) || !!document.querySelector('.videoPlayerContainer');
  }

  function closePopup() {
    if (!popup) { return; }
    popup.node.remove();
    document.removeEventListener('keydown', popup.onKey, true);
    if (popup.focus && popup.focus.focus) { popup.focus.focus(); }
    popup = null;
  }

  function showNext() {
    if (popup || panel || !data || !data.appearance.popups || busy()) { return; }
    var queue = unread();
    if (!queue.length) { return; }
    var note = queue[queue.length - 1];
    var layout = data.appearance.layout;

    var root = dress(el('div', 'jn-pop'));
    root.setAttribute('data-layout', layout);
    var card = el('div', 'jn-card');
    card.setAttribute('role', layout === 'spotlight' ? 'dialog' : 'status');
    card.setAttribute('aria-label', heading(note) + ': ' + note.title);
    if (layout === 'spotlight') { card.setAttribute('aria-modal', 'true'); }

    function done() {
      closePopup();
      markRead([note.id]);
      window.setTimeout(showNext, 350);
    }

    var x = button('jn-x', '\u00d7', done);
    x.setAttribute('aria-label', 'Close');
    card.appendChild(x);
    if (note.itemId) { card.appendChild(image(note.itemId, 'Backdrop/0', 440)); }

    var body = el('div', 'jn-body');
    body.appendChild(el('p', 'jn-kicker', heading(note)));
    body.appendChild(el('h2', 'jn-title', note.title));
    body.appendChild(el('p', 'jn-text', note.text));
    var actions = el('div', 'jn-actions');
    var primary = null;
    if (note.itemId) {
      primary = button('jn-btn jn-btn--primary', 'Watch now', function () { done(); openItem(note.itemId); });
      actions.appendChild(primary);
    }
    var ok = button('jn-btn', note.itemId ? 'Later' : 'Got it', done);
    actions.appendChild(ok);
    if (queue.length > 1) {
      actions.appendChild(button('jn-btn jn-btn--link', 'Dismiss all', function () {
        closePopup();
        markRead(queue.map(function (n) { return n.id; }));
      }));
      actions.appendChild(el('span', 'jn-count', '+' + (queue.length - 1) + ' more'));
    }
    body.appendChild(actions);
    card.appendChild(body);
    root.appendChild(card);

    popup = {
      node: root,
      id: note.id,
      focus: document.activeElement,
      onKey: function (event) {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); done(); }
      }
    };
    document.addEventListener('keydown', popup.onKey, true);
    document.body.appendChild(root);
    if (layout === 'spotlight') { (primary || ok).focus(); }
  }

  /* ---------- panel ---------- */

  function closePanel() {
    if (!panel) { return; }
    panel.scrim.remove();
    panel.node.remove();
    document.removeEventListener('keydown', panel.onKey, true);
    panel = null;
    if (bell) { bell.focus(); }
  }

  function openPanel() {
    if (panel) { closePanel(); return; }
    closePopup();
    var scrim = dress(el('div', 'jn-scrim'));
    scrim.addEventListener('click', closePanel);
    var node = el('aside', 'jn-panel');
    node.setAttribute('role', 'dialog');
    node.setAttribute('aria-label', 'Notifications');
    panel = {
      node: node,
      scrim: scrim,
      onKey: function (event) {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closePanel(); }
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
    var typing = node.contains(document.activeElement) && /INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName);
    if (typing) { return; }
    node.removeAttribute('style');
    dress(node);
    dress(panel.scrim);
    node.textContent = '';

    var head = el('div', 'jn-head');
    var x = button('jn-x', '\u00d7', closePanel);
    x.setAttribute('aria-label', 'Close');
    head.appendChild(x);
    head.appendChild(el('h2', null, 'JellyNotify'));
    var tabs = el('div', 'jn-tabs');
    tabs.setAttribute('role', 'tablist');
    var names = [['inbox', 'Notifications']];
    if (data.wishes) { names.push(['wishes', 'Wishlist']); }
    names.push(['look', 'Appearance']);
    if (tab === 'wishes' && !data.wishes) { tab = 'inbox'; }
    names.forEach(function (entry) {
      var item = button('jn-tab', entry[1], function () { tab = entry[0]; render(); });
      item.setAttribute('role', 'tab');
      item.setAttribute('aria-selected', String(tab === entry[0]));
      tabs.appendChild(item);
    });
    head.appendChild(tabs);
    node.appendChild(head);

    var scroll = el('div', 'jn-scroll');
    ({ inbox: renderInbox, wishes: renderWishes, look: renderAppearance })[tab](scroll);
    node.appendChild(scroll);
  }

  function renderInbox(parent) {
    if (!data.notifications.length) {
      parent.appendChild(el('p', 'jn-empty', 'Nothing here yet. You will be told when a request is ready.'));
      return;
    }
    var bar = el('div', 'jn-actions');
    bar.style.margin = '0 0 12px';
    bar.appendChild(button('jn-btn jn-btn--link', 'Mark all as read', function () {
      markRead(unread().map(function (n) { return n.id; }));
      render();
    }));
    bar.appendChild(button('jn-btn jn-btn--link', 'Clear', function () {
      data.notifications = [];
      updateBadge();
      render();
      call('DELETE', 'Me/Notifications').catch(function () {});
    }));
    parent.appendChild(bar);
    data.notifications.forEach(function (note) {
      var row = button('jn-row', null, function () {
        markRead([note.id]);
        if (note.itemId) { openItem(note.itemId); } else { render(); }
      });
      if (note.itemId) { row.appendChild(image(note.itemId, 'Primary', 160)); }
      var main = el('span', 'jn-row-main');
      main.appendChild(el('span', 'jn-row-title', note.title));
      main.appendChild(el('span', 'jn-row-sub', note.text));
      main.appendChild(el('span', 'jn-row-sub', heading(note) + ' \u00b7 ' + when(note.created)));
      row.appendChild(main);
      if (!note.read && !dismissed[note.id]) { row.appendChild(el('span', 'jn-dot')); }
      parent.appendChild(row);
    });
  }

  function field(label, control) {
    var wrap = el('label', 'jn-field', label);
    wrap.appendChild(control);
    return wrap;
  }

  function renderWishes(parent) {
    var form = el('form');
    var title = el('input');
    title.type = 'text';
    title.required = true;
    title.maxLength = 150;
    var type = el('select');
    [['movie', 'Movie'], ['series', 'Series'], ['music', 'Music'], ['book', 'Book']].forEach(function (entry) {
      var option = el('option', null, entry[1]);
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
    form.appendChild(field('Title', title));
    form.appendChild(field('Type', type));
    form.appendChild(field('Year (optional)', year));
    form.appendChild(field('Note (optional)', extra));
    var submit = el('button', 'jn-btn jn-btn--primary', 'Add wish');
    submit.type = 'submit';
    form.appendChild(submit);
    var result = el('p', 'jn-note');
    result.setAttribute('role', 'status');
    form.appendChild(result);
    form.addEventListener('submit', function (event) {
      event.preventDefault();
      submit.disabled = true;
      call('POST', 'Me/Wishes', { title: title.value, mediaType: type.value, year: year.value ? Number(year.value) : null, note: extra.value }).then(function (answer) {
        submit.disabled = false;
        result.textContent = answer.message;
        if (answer.ok) {
          document.activeElement.blur();
          refresh();
        }
      }, function () {
        submit.disabled = false;
        result.textContent = 'That did not work. Please try again.';
      });
    });
    parent.appendChild(form);

    data.wishes.forEach(function (wish) {
      var row = el('div', 'jn-row');
      var main = el('span', 'jn-row-main');
      main.appendChild(el('span', 'jn-row-title', wish.title + (wish.year ? ' (' + wish.year + ')' : '')));
      main.appendChild(el('span', 'jn-row-sub', wish.mediaType + ' \u00b7 ' + wish.status + ' \u00b7 ' + when(wish.created)));
      row.appendChild(main);
      row.appendChild(button('jn-btn jn-btn--link', 'Remove', function () {
        data.wishes = data.wishes.filter(function (w) { return w.id !== wish.id; });
        render();
        call('DELETE', 'Me/Wishes/' + wish.id).catch(function () {});
      }));
      parent.appendChild(row);
    });
  }

  function savePreferences() {
    var look = data.appearance;
    call('POST', 'Me/Preferences', { theme: look.theme, layout: look.layout, accent: look.accent || null, popups: look.popups }).catch(function () {});
  }

  function choices(parent, label, values, current, decorate, pick) {
    parent.appendChild(el('h3', null, label));
    var grid = el('div', 'jn-choices');
    values.forEach(function (value) {
      var choice = button('jn-choice', null, function () { pick(value); savePreferences(); render(); });
      decorate(choice, value);
      choice.appendChild(document.createTextNode(value));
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
    label.appendChild(document.createTextNode(' Show popups when something is ready'));
    parent.appendChild(label);

    if (!look.customizable) {
      parent.appendChild(el('p', 'jn-note', 'The look is set by your server administrator.'));
      return;
    }

    choices(parent, 'Theme', look.themes, look.theme, function (choice, value) {
      choice.classList.add('jn');
      choice.setAttribute('data-theme', value);
      choice.appendChild(el('span', 'jn-swatch'));
    }, function (value) { look.theme = value; look.accent = null; });
    choices(parent, 'Popup style', look.layouts, look.layout, function () {}, function (value) { look.layout = value; });

    var color = el('input');
    color.type = 'color';
    color.value = look.accent || '#6ea8ff';
    color.addEventListener('change', function () { look.accent = color.value; color.blur(); savePreferences(); render(); });
    parent.appendChild(field('Own accent color ', color));
    if (look.accent) {
      parent.appendChild(button('jn-btn jn-btn--link', 'Use the theme color', function () { look.accent = null; savePreferences(); render(); }));
    }
    parent.appendChild(button('jn-btn', 'Preview popup', function () {
      closePanel();
      var sample = { id: 'preview', kind: 'available', title: 'Example title', text: 'This is how your popups look.', created: new Date().toISOString(), read: false, itemId: null };
      var recent = data.notifications.filter(function (n) { return n.itemId; })[0];
      if (recent) { sample.itemId = recent.itemId; }
      var saved = data.notifications;
      var popupsOn = look.popups;
      delete dismissed.preview;
      data.notifications = [sample];
      look.popups = true;
      showNext();
      data.notifications = saved;
      look.popups = popupsOn;
    }));
  }

  /* ---------- bell and polling ---------- */

  function createBell() {
    var node = el('button', 'headerButton headerButtonRight paper-icon-button-light jn-bell');
    node.type = 'button';
    node.title = 'JellyNotify';
    var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    var path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    path.setAttribute('d', 'M12 22a2 2 0 0 0 2-2h-4a2 2 0 0 0 2 2zm6-6v-5c0-3.070-1.630-5.640-4.500-6.320V4a1.500 1.500 0 0 0-3 0v.680C7.640 5.360 6 7.920 6 11v5l-2 2v1h16v-1l-2-2z');
    svg.appendChild(path);
    node.appendChild(svg);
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
    bell.setAttribute('aria-label', count ? count + ' new notifications' : 'Notifications');
  }

  function reset() {
    closePopup();
    closePanel();
    if (bell) { bell.remove(); bell = null; }
    data = null;
    dismissed = {};
  }

  var loading = false;

  function refresh() {
    if (!signedIn()) { if (userId) { userId = null; reset(); } return; }
    if (api().getCurrentUserId() !== userId) {
      reset();
      userId = api().getCurrentUserId();
    }
    if (loading) { return; }
    loading = true;
    call('GET', 'Me').then(function (result) {
      loading = false;
      data = result;
      data.notifications.forEach(function (n) { if (dismissed[n.id]) { n.read = true; } });
      placeBell();
      updateBadge();
      render();
      if (popup && !unread().some(function (n) { return n.id === popup.id; }) && popup.id !== 'preview') { closePopup(); }
      showNext();
    }, function () { loading = false; });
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
      if (!data || api().getCurrentUserId() !== userId) { refresh(); return; }
      placeBell();
      if (popup && busy()) { closePopup(); }
    }, 1500);
    window.addEventListener('hashchange', function () { closePanel(); window.setTimeout(function () { placeBell(); showNext(); }, 800); });
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { refresh(); } });
  }

  start();
})();
