/*
 * Hospital Appointment Service — vanilla JS SOAP 1.1 client.
 *
 * Every call builds a real SOAP envelope, POSTs it with fetch() (Content-Type text/xml + SOAPAction),
 * parses the XML response with DOMParser and turns <soap:Fault> into a readable error.
 *
 * BACKEND_SOAP_URL is chosen automatically (local API on localhost, Render API on GitHub Pages).
 * It can also be overridden at runtime with ?api=<url> or the ⚙ settings panel.
 */
const LOCAL_SOAP_URL = 'http://localhost:5000/HospitalService.svc';
const CLOUD_SOAP_URL = 'https://hospital-appointment-soap.onrender.com/HospitalService.svc'; // Render
// Opened from this machine (localhost / file://) -> local API; opened from GitHub Pages -> the Render API.
const BACKEND_SOAP_URL = ['localhost', '127.0.0.1', '[::1]', ''].includes(location.hostname) ? LOCAL_SOAP_URL : CLOUD_SOAP_URL;

const SOAP_ENV_NS = 'http://schemas.xmlsoap.org/soap/envelope/';
const SERVICE_NS = 'http://seng315.group1/hospital';
const CONTRACT = 'IHospitalService';
const FEED_INTERVAL_MS = 4000;
const STATUS_INTERVAL_MS = 30000;
const STORAGE_KEY = 'hospital.backendSoapUrl';

/* ============================================================== configuration */

function resolveBackendUrl() {
  const fromQuery = new URLSearchParams(location.search).get('api');
  if (fromQuery) {
    localStorage.setItem(STORAGE_KEY, fromQuery);
    return fromQuery;
  }
  return localStorage.getItem(STORAGE_KEY) || BACKEND_SOAP_URL;
}

let soapUrl = resolveBackendUrl();
const baseUrl = () => soapUrl.replace(/\/HospitalService\.svc\/?$/i, '');

/* ============================================================== SOAP client */

class SoapFaultError extends Error {
  constructor(message, code, operation) {
    super(message);
    this.code = code || 'SOAP_FAULT';
    this.operation = operation;
  }
}

class NetworkError extends Error {
  constructor(message) {
    super(message);
    this.code = 'NETWORK_ERROR';
  }
}

const escapeXml = (value) => String(value)
  .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
  .replace(/"/g, '&quot;').replace(/'/g, '&apos;');

/**
 * Serializes ordered [name, value] pairs. Order matters: the server's DataContractSerializer
 * reads members in their declared order. null/undefined/'' values are omitted.
 */
function toXml(pairs, indent = '        ') {
  return pairs
    .filter(([, value]) => value !== null && value !== undefined && value !== '')
    .map(([name, value]) => Array.isArray(value)
      ? `${indent}<${name}>\n${toXml(value, indent + '  ')}\n${indent}</${name}>`
      : `${indent}<${name}>${escapeXml(value)}</${name}>`)
    .join('\n');
}

function buildEnvelope(operation, params) {
  const body = params.length ? `\n${toXml(params)}\n      ` : '';
  return `<?xml version="1.0" encoding="utf-8"?>
<soap:Envelope xmlns:soap="${SOAP_ENV_NS}">
  <soap:Body>
    <${operation} xmlns="${SERVICE_NS}">${body}</${operation}>
  </soap:Body>
</soap:Envelope>`;
}

/**
 * Calls a SOAP operation and returns its <OperationResult> element.
 * Throws SoapFaultError for <soap:Fault> responses and NetworkError when the backend is unreachable.
 */
async function soapCall(operation, params = [], { silent = false } = {}) {
  const soapAction = `"${SERVICE_NS}/${CONTRACT}/${operation}"`;
  const requestXml = buildEnvelope(operation, params);
  const started = performance.now();
  let response;
  let text = '';

  try {
    response = await fetch(soapUrl, {
      method: 'POST',
      headers: { 'Content-Type': 'text/xml; charset=utf-8', SOAPAction: soapAction },
      body: requestXml,
    });
    text = await response.text();
  } catch (err) {
    Inspector.record({ operation, soapAction, requestXml, responseXml: `<!-- ${err.message} -->`, status: 'network error', ms: performance.now() - started, silent });
    setPill('api', false);
    throw new NetworkError(`Cannot reach the SOAP backend at ${soapUrl}. Is it running, and is the URL correct?`);
  }

  Inspector.record({ operation, soapAction, requestXml, responseXml: text, status: response.status, ms: performance.now() - started, silent });
  setPill('api', true);

  const doc = new DOMParser().parseFromString(text, 'application/xml');
  if (doc.getElementsByTagName('parsererror').length) {
    throw new SoapFaultError(`The server returned a non-SOAP response (HTTP ${response.status}).`, `HTTP_${response.status}`, operation);
  }

  const fault = doc.getElementsByTagNameNS(SOAP_ENV_NS, 'Fault')[0];
  if (fault) {
    const faultString = fault.getElementsByTagName('faultstring')[0]?.textContent?.trim() || 'Unknown SOAP fault';
    const errorCode = fault.getElementsByTagNameNS(SERVICE_NS, 'ErrorCode')[0]?.textContent
      || fault.getElementsByTagName('faultcode')[0]?.textContent?.split(':').pop();
    throw new SoapFaultError(faultString, errorCode, operation);
  }

  const result = doc.getElementsByTagNameNS(SERVICE_NS, `${operation}Result`)[0];
  if (!result) throw new SoapFaultError(`Missing ${operation}Result in the SOAP response.`, 'BAD_RESPONSE', operation);
  return result;
}

/* XML → plain objects */
const childElements = (el) => Array.from(el.children);
function toObject(el) {
  const obj = {};
  for (const child of childElements(el)) {
    obj[child.localName] = child.children.length ? toObject(child) : child.textContent;
  }
  return obj;
}
const toList = (resultEl) => childElements(resultEl).map(toObject);

/* Typed API */
const Api = {
  registerPatient: async (p) => toObject(await soapCall('RegisterPatient', [['patient', [
    ['FullName', p.fullName], ['NationalId', p.nationalId], ['Phone', p.phone], ['Email', p.email],
  ]]])),
  getPatientByNationalId: async (nid) => toObject(await soapCall('GetPatientByNationalId', [['nationalId', nid]])),
  getAllDoctors: async () => toList(await soapCall('GetAllDoctors')),
  getAvailableSlots: async (doctorId, opts) => toList(await soapCall('GetAvailableSlots', [['doctorId', doctorId]], opts)),
  bookAppointment: async (r) => toObject(await soapCall('BookAppointment', [['request', [
    ['PatientId', r.patientId], ['DoctorId', r.doctorId], ['AvailabilityId', r.availabilityId], ['Notes', r.notes],
  ]]])),
  cancelAppointment: async (id) => toObject(await soapCall('CancelAppointment', [['appointmentId', id]])),
  getPatientAppointments: async (nid, opts) => toList(await soapCall('GetPatientAppointments', [['nationalId', nid]], opts)),
  getRecentNotifications: async (count, opts) => toList(await soapCall('GetRecentNotifications', [['count', count]], opts)),
};

/* ============================================================== UI helpers */

const $ = (sel) => document.querySelector(sel);
const escapeHtml = (value) => String(value ?? '')
  .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

const dateFmt = new Intl.DateTimeFormat('en-GB', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' });
const timeFmt = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const formatDate = (isoDate) => dateFmt.format(new Date(`${isoDate}T00:00:00`));

function relativeTime(date) {
  const seconds = Math.round((Date.now() - date.getTime()) / 1000);
  if (seconds < 5) return 'just now';
  if (seconds < 60) return `${seconds}s ago`;
  if (seconds < 3600) return `${Math.floor(seconds / 60)} min ago`;
  return timeFmt.format(date);
}

function setBusy(button, busy) {
  button.disabled = busy;
  button.classList.toggle('loading', busy);
}

function showFeedback(el, kind, message, code) {
  el.className = `feedback ${kind}`;
  el.innerHTML = `${code ? `<span class="code">${escapeHtml(code)}</span>` : ''}${escapeHtml(message)}`;
}

function clearFeedback(el) {
  el.className = 'feedback';
  el.innerHTML = '';
}

function toast(kind, title, message) {
  const node = document.createElement('div');
  node.className = `toast ${kind}`;
  node.innerHTML = `<strong>${escapeHtml(title)}</strong>${escapeHtml(message)}`;
  $('#toasts').appendChild(node);
  setTimeout(() => node.remove(), 5500);
}

function reportError(feedbackEl, err) {
  const code = err.code || 'ERROR';
  showFeedback(feedbackEl, 'err', err.message, code);
  toast('err', err instanceof SoapFaultError ? `SOAP Fault · ${code}` : 'Request failed', err.message);
}

function setPill(name, ok) {
  const pill = $(`#status-${name}`);
  pill.classList.toggle('ok', ok === true);
  pill.classList.toggle('bad', ok === false);
}

/* ============================================================== SOAP XML inspector */

const Inspector = {
  last: null,
  includePolling: false,

  record(call) {
    if (call.silent && !this.includePolling) return;
    this.last = call;
    this.render();
  },

  pretty(xml) {
    const doc = new DOMParser().parseFromString(xml, 'application/xml');
    if (!xml.trim() || doc.getElementsByTagName('parsererror').length) return xml;
    const lines = [];
    const walk = (node, depth) => {
      const pad = '  '.repeat(depth);
      if (node.nodeType === Node.COMMENT_NODE) { lines.push(`${pad}<!--${node.nodeValue}-->`); return; }
      if (node.nodeType !== Node.ELEMENT_NODE) return;
      const attrs = Array.from(node.attributes).map((a) => ` ${a.name}="${escapeXml(a.value)}"`).join('');
      const elements = Array.from(node.childNodes).filter((c) => c.nodeType === Node.ELEMENT_NODE || c.nodeType === Node.COMMENT_NODE);
      const text = Array.from(node.childNodes).filter((c) => c.nodeType === Node.TEXT_NODE || c.nodeType === Node.CDATA_SECTION_NODE)
        .map((c) => c.nodeValue).join('').trim();
      if (!elements.length && !text) lines.push(`${pad}<${node.nodeName}${attrs}/>`);
      else if (!elements.length) lines.push(`${pad}<${node.nodeName}${attrs}>${escapeXml(text)}</${node.nodeName}>`);
      else {
        lines.push(`${pad}<${node.nodeName}${attrs}>`);
        elements.forEach((c) => walk(c, depth + 1));
        lines.push(`${pad}</${node.nodeName}>`);
      }
    };
    walk(doc.documentElement, 0);
    return lines.join('\n');
  },

  highlight(xml) {
    return escapeHtml(xml)
      .replace(/(&lt;!--[\s\S]*?--&gt;)/g, '<span class="x-comment">$1</span>')
      .replace(/(&lt;\/?)([\w:.-]+)((?:\s+[\w:.-]+=&quot;[^&]*?&quot;)*)(\s*\/?&gt;)/g, (m, open, name, attrs, close) => {
        const attrHtml = attrs.replace(/([\w:.-]+)=(&quot;.*?&quot;)/g, '<span class="x-attr">$1</span>=<span class="x-val">$2</span>');
        const cls = /Fault|faultstring|faultcode|ErrorCode/.test(name) ? 'x-tag x-fault' : 'x-tag';
        return `<span class="${cls}">${open}${name}</span>${attrHtml}<span class="x-tag">${close}</span>`;
      })
      // element text between an opening tag and its closing tag (tags are already wrapped in spans here)
      .replace(/(&gt;<\/span>)([^<\n]+?)(<span class="x-tag[^"]*">&lt;\/)/g, '$1<span class="x-text">$2</span>$3');
  },

  render() {
    const c = this.last;
    if (!c) return;
    const ok = typeof c.status === 'number' && c.status < 400;
    $('#inspector-meta').innerHTML =
      `${escapeHtml(c.operation)} · <span class="${ok ? 'http-ok' : 'http-err'}">HTTP ${escapeHtml(c.status)}</span> · ${Math.round(c.ms)} ms`;
    $('#xml-request').innerHTML = this.highlight(`POST ${soapUrl}\nContent-Type: text/xml; charset=utf-8\nSOAPAction: ${c.soapAction}\n\n${this.pretty(c.requestXml)}`);
    $('#xml-response').innerHTML = this.highlight(this.pretty(c.responseXml));
  },

  init() {
    $('#inspect-polling').addEventListener('change', (e) => { this.includePolling = e.target.checked; });
    document.querySelectorAll('[data-copy]').forEach((btn) => btn.addEventListener('click', async () => {
      if (!this.last) return;
      const which = btn.dataset.copy === 'request' ? this.last.requestXml : this.last.responseXml;
      await navigator.clipboard?.writeText(which);
      btn.textContent = 'Copied';
      setTimeout(() => { btn.textContent = 'Copy'; }, 1200);
    }));
  },
};

/* ============================================================== 1. Registration */

/* ---------- phone: country calling code + digit limits per country (data: countries.js / libphonenumber) */

const DEFAULT_COUNTRY = 'TR';
/** The phone box never accepts more than 10 digits (spaces, ( ) and - are not counted). */
const MAX_PHONE_DIGITS = 10;
const Phone = {
  countries: [],

  init() {
    const names = (() => {
      try { return new Intl.DisplayNames(['en'], { type: 'region' }); } catch { return null; }
    })();
    this.countries = (window.PHONE_COUNTRIES || [])
      .map((c) => ({ ...c, name: names?.of(c.r) || c.r }))
      .sort((a, b) => a.name.localeCompare(b.name, 'en'));
    $('#reg-country').innerHTML = this.countries
      .map((c) => `<option value="${c.r}">${escapeHtml(c.name)} (+${c.c})</option>`).join('');
    this.reset();
    $('#reg-country').addEventListener('change', () => this.update());
    const box = $('#reg-phone');
    // Typing: refuse a digit once the limit is reached (unless it replaces selected digits).
    box.addEventListener('beforeinput', (e) => {
      if (!e.inputType.startsWith('insert') || e.inputType === 'insertFromPaste') return;
      const typed = (e.data || '').replace(/\D/g, '');
      if (!typed) return;
      const selected = box.value.slice(box.selectionStart, box.selectionEnd).replace(/\D/g, '').length;
      const current = box.value.replace(/\D/g, '').length;
      const startsWithTrunk = this.current()?.p === '0' && current === 0 && typed.startsWith('0');
      if (!startsWithTrunk && current - selected + typed.length > this.cap()) e.preventDefault();
    });
    // Every change (typing, paste, drag-drop, autofill) is cleaned and cut to the limit.
    box.addEventListener('input', () => {
      box.value = this.sanitize(box.value);
      this.update();
    });
  },

  reset() {
    $('#reg-country').value = DEFAULT_COUNTRY;
    this.update();
  },

  current() {
    return this.countries.find((c) => c.r === $('#reg-country').value) || this.countries[0];
  },

  /** Digit limit for the selected country: its longest valid length, but never more than 10. */
  cap() {
    const c = this.current();
    return Math.min(MAX_PHONE_DIGITS, Math.max(...(c?.l?.length ? c.l : [MAX_PHONE_DIGITS])));
  },

  /** Keeps digits, spaces, ( ) -; drops a leading trunk "0" (0532 → 532); cuts after the digit limit. */
  sanitize(raw) {
    let v = raw.replace(/[^\d\s()-]/g, '').replace(/^\s+/, '');
    if (this.current()?.p === '0') v = v.replace(/^0+/, '');
    let count = 0, out = '';
    for (const ch of v) {
      if (/\d/.test(ch)) { if (count === this.cap()) break; count++; }
      out += ch;
    }
    return out;
  },

  /** National digits without a leading trunk prefix (e.g. Turkish "0532…" → "532…"). */
  digits() {
    const c = this.current();
    let d = $('#reg-phone').value.replace(/\D/g, '');
    // A trunk prefix "0" never starts a real number (Türkiye, UK, Germany …): always drop it.
    // Other prefixes (e.g. "8" in Russia) can also be a real first digit, so drop them only when that fixes the length.
    if (c?.p && d.startsWith(c.p) &&
        (c.p === '0' || (!c.l.includes(d.length) && c.l.includes(d.length - c.p.length)))) d = d.slice(c.p.length);
    return d;
  },

  lengthText(l) {
    if (!l.length) return 'any length';
    const contiguous = l.every((n, i) => i === 0 || n === l[i - 1] + 1);
    return (l.length === 1 ? `${l[0]}` : contiguous ? `${l[0]}–${l.at(-1)}` : l.join(' or ')) + ' digits';
  },

  update() {
    const c = this.current();
    if (!c) return;
    const input = $('#reg-phone');
    const hint = $('#phone-hint');
    const cap = this.cap();
    // Changing country can lower the limit: re-apply it to what is already typed.
    const cleaned = this.sanitize(input.value);
    if (cleaned !== input.value) input.value = cleaned;
    input.maxLength = cap + 6; // the digit limit plus room for spaces / brackets
    const example = (c.e || '').replace(/\D/g, '').length <= cap ? c.e : '';
    input.placeholder = example || ''.padEnd(cap, '0');
    const allowed = c.l.filter((n) => n <= cap);
    const n = this.digits().length;
    hint.className = 'field-hint' + (n === 0 ? '' : allowed.includes(n) ? ' ok' : ' bad');
    hint.textContent = allowed.length
      ? `${c.name} +${c.c}: ${this.lengthText(allowed)} after the country code (max ${MAX_PHONE_DIGITS})` +
        (example ? `, e.g. +${c.c} ${example}` : '') + ` · ${n}/${cap}`
      : `${c.name} +${c.c}: numbers there are longer than ${MAX_PHONE_DIGITS} digits and cannot be entered here.`;
  },

  /** Value sent to the server, e.g. "+90 5321112233" (validated there with libphonenumber). */
  value() {
    const d = this.digits();
    return d ? `+${this.current().c} ${d}` : '';
  },
};

function initRegistration() {
  const form = $('#register-form');
  const feedback = $('#register-feedback');
  Phone.init();

  // Light, non-blocking hint while typing; the authoritative validation happens on the server (SOAP fault).
  $('#reg-nid').addEventListener('input', (e) => {
    e.target.classList.toggle('invalid', e.target.value.length > 0 && !/^\d*$/.test(e.target.value));
  });

  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    const button = form.querySelector('button[type=submit]');
    clearFeedback(feedback);
    setBusy(button, true);
    try {
      const patient = await Api.registerPatient({
        fullName: $('#reg-name').value,
        nationalId: $('#reg-nid').value.trim(),
        phone: Phone.value(),
        email: $('#reg-email').value,
      });
      showFeedback(feedback, 'ok', `Registered ${patient.FullName} — Patient #${patient.Id} (phone ${patient.Phone}). You can book an appointment now.`, 'OK');
      toast('ok', 'Patient registered', `${patient.FullName} (#${patient.Id})`);
      selectPatient(patient);
      $('#appts-nid').value = patient.NationalId;
      form.reset();
      Phone.reset();
    } catch (err) {
      reportError(feedback, err);
    } finally {
      setBusy(button, false);
    }
  });
}

/* ============================================================== 2. Booking */

const booking = { patient: null, doctors: [], slots: [], selectedSlot: null };

function selectPatient(patient) {
  booking.patient = patient;
  $('#book-patient-id').value = patient.Id;
  $('#book-patient-nid').value = patient.NationalId;
  const chip = $('#patient-chip');
  chip.hidden = false;
  chip.textContent = `Booking for ${patient.FullName} · Patient #${patient.Id}`;
  updateBookButton();
}

async function loadDoctors() {
  const select = $('#doctor-select');
  try {
    booking.doctors = await Api.getAllDoctors();
    const byDept = booking.doctors.reduce((acc, d) => ((acc[d.Department] ||= []).push(d), acc), {});
    select.innerHTML = '<option value="">— Select a doctor —</option>' + Object.entries(byDept).map(([dept, docs]) =>
      `<optgroup label="${escapeHtml(dept)}">${docs.map((d) =>
        `<option value="${escapeHtml(d.Id)}">${escapeHtml(`${d.Title} ${d.FullName}`)}</option>`).join('')}</optgroup>`).join('');
  } catch (err) {
    select.innerHTML = '<option value="">Doctors unavailable — check backend</option>';
    if (!(err instanceof NetworkError)) toast('err', 'Could not load doctors', err.message);
  }
}

/**
 * Follow-up reloads after a booking/cancellation pass silent: true so the SOAP inspector keeps
 * showing the call the user actually made (BookAppointment / CancelAppointment / the fault).
 */
async function loadSlots({ keepSelection = false, highlightId = null, silent = false } = {}) {
  const doctorId = $('#doctor-select').value;
  const container = $('#slots');
  if (!keepSelection) selectSlot(null);
  if (!doctorId) {
    container.className = 'slots empty-state';
    container.textContent = 'Select a doctor to see upcoming time slots.';
    return;
  }
  if (!silent) {
    container.className = 'slots empty-state';
    container.textContent = 'Loading slots…';
  }
  try {
    booking.slots = await Api.getAvailableSlots(doctorId, { silent });
    if (keepSelection && booking.selectedSlot) {
      selectSlot(booking.slots.find((s) => s.Id === booking.selectedSlot.Id) || null);
    }
    renderSlots(highlightId);
  } catch (err) {
    container.textContent = err.message;
  }
}

function renderSlots(highlightId) {
  const container = $('#slots');
  if (!booking.slots.length) {
    container.className = 'slots empty-state';
    container.textContent = 'No upcoming slots for this doctor.';
    return;
  }
  const allowBooked = $('#allow-booked').checked;
  const byDay = booking.slots.reduce((acc, s) => ((acc[s.AvailableDate] ||= []).push(s), acc), {});
  container.className = 'slots';
  // Group the (up to 4) weeks: a label before the first day of each Monday-based week.
  const days = Object.keys(byDay);
  const weekStart = (iso) => { const d = new Date(`${iso}T00:00:00`); d.setDate(d.getDate() - ((d.getDay() + 6) % 7)); return d; };
  const shortFmt = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });
  let lastWeek = null, weekNo = 0;
  container.innerHTML = Object.entries(byDay).map(([day, slots]) => {
    const free = slots.filter((s) => s.IsBooked !== 'true').length;
    const ws = weekStart(day).getTime();
    let label = '';
    if (ws !== lastWeek) {
      lastWeek = ws; weekNo++;
      const weekDays = days.filter((d) => weekStart(d).getTime() === ws);
      label = `<div class="week-label">Week ${weekNo} · ${shortFmt.format(new Date(`${weekDays[0]}T00:00:00`))} – ${shortFmt.format(new Date(`${weekDays.at(-1)}T00:00:00`))}</div>`;
    }
    return `${label}<div class="slot-day"><h3>${escapeHtml(formatDate(day))} <span>· ${free}/${slots.length} free</span></h3>
      <div class="slot-list">${slots.map((s) => {
        const booked = s.IsBooked === 'true';
        const selected = booking.selectedSlot?.Id === s.Id;
        const classes = ['slot', booked && 'booked', selected && 'selected', String(highlightId) === s.Id && 'just-booked'].filter(Boolean).join(' ');
        return `<button type="button" class="${classes}" data-slot="${escapeHtml(s.Id)}" ${booked && !allowBooked ? 'disabled' : ''}
          title="Slot #${escapeHtml(s.Id)} · ${escapeHtml(s.StartTime)}–${escapeHtml(s.EndTime)}${booked ? ' · booked' : ''}">${escapeHtml(s.StartTime)}</button>`;
      }).join('')}</div></div>`;
  }).join('');
}

function selectSlot(slot) {
  booking.selectedSlot = slot;
  const box = $('#selected-slot');
  box.className = 'selected-slot';
  if (!slot) {
    box.textContent = 'No slot selected';
  } else {
    const doctor = booking.doctors.find((d) => d.Id === slot.DoctorId);
    box.classList.add(slot.IsBooked === 'true' ? 'warn' : 'active');
    box.textContent = `${formatDate(slot.AvailableDate)} · ${slot.StartTime}–${slot.EndTime}` +
      (doctor ? ` · ${doctor.Title} ${doctor.FullName}` : '') + ` (slot #${slot.Id})` +
      (slot.IsBooked === 'true' ? ' — already booked: the server will reject this' : '');
  }
  updateBookButton();
}

function updateBookButton() {
  $('#book-btn').disabled = !(booking.selectedSlot && $('#book-patient-id').value);
}

function initBooking() {
  const feedback = $('#book-feedback');

  $('#doctor-select').addEventListener('change', () => { clearFeedback(feedback); loadSlots(); });
  $('#refresh-slots').addEventListener('click', () => loadSlots({ keepSelection: true }));
  $('#allow-booked').addEventListener('change', () => renderSlots());
  $('#book-patient-id').addEventListener('input', () => {
    booking.patient = null;
    $('#patient-chip').hidden = true;
    updateBookButton();
  });

  $('#slots').addEventListener('click', (e) => {
    const btn = e.target.closest('[data-slot]');
    if (!btn) return;
    const slot = booking.slots.find((s) => s.Id === btn.dataset.slot);
    selectSlot(booking.selectedSlot?.Id === slot.Id ? null : slot);
    renderSlots();
  });

  $('#find-patient').addEventListener('click', async () => {
    // Keep a direct reference: event.currentTarget becomes null once the handler awaits,
    // which used to leave the button spinning forever.
    const button = $('#find-patient');
    const idBox = $('#book-patient-id');
    const nidBox = $('#book-patient-nid');
    let nid = nidBox.value.trim();
    // An 11-digit value typed into the "Patient #" box is a National ID: move it to the right box.
    if (!nid && /^\d{11}$/.test(idBox.value.trim())) {
      nid = idBox.value.trim();
      nidBox.value = nid;
      idBox.value = '';
    }
    clearFeedback(feedback);
    if (!/^\d{11}$/.test(nid)) {
      showFeedback(feedback, 'err', 'Type the 11-digit National ID of a registered patient, then press Find.', 'NATIONAL_ID_REQUIRED');
      nidBox.focus();
      return;
    }
    setBusy(button, true);
    try {
      const patient = await Api.getPatientByNationalId(nid);
      selectPatient(patient);
      $('#appts-nid').value = patient.NationalId;
      showFeedback(feedback, 'ok', `Found ${patient.FullName} — Patient #${patient.Id}. Now choose a doctor and a slot.`, 'OK');
    } catch (err) {
      reportError(feedback, err);
    } finally {
      setBusy(button, false);
    }
  });
  $('#book-patient-nid').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') { e.preventDefault(); $('#find-patient').click(); }
  });

  $('#book-btn').addEventListener('click', async (e) => {
    const button = e.currentTarget;
    clearFeedback(feedback);
    setBusy(button, true);
    try {
      const appt = await Api.bookAppointment({
        patientId: $('#book-patient-id').value,
        doctorId: $('#doctor-select').value,
        availabilityId: booking.selectedSlot.Id,
        notes: $('#book-notes').value.trim(),
      });
      showFeedback(feedback, 'ok',
        `Appointment #${appt.Id} confirmed for ${appt.PatientName} with ${appt.DoctorName} on ${formatDate(appt.AppointmentDate)} at ${appt.StartTime}. ` +
        'A confirmation event was published to Redis (see the live feed).', appt.Status.toUpperCase());
      toast('ok', 'Appointment confirmed', `#${appt.Id} · ${appt.DoctorName} · ${appt.StartTime}`);
      $('#book-notes').value = '';
      const nid = booking.patient?.NationalId;
      await loadSlots({ highlightId: appt.AvailabilityId, silent: true });
      if (nid) { $('#appts-nid').value = nid; await loadAppointments({ silent: true }); }
      Feed.refreshSoon();
    } catch (err) {
      reportError(feedback, err);
      if (err.code === 'SLOT_ALREADY_BOOKED') loadSlots({ keepSelection: true, silent: true });
    } finally {
      setBusy(button, false);
      updateBookButton();
    }
  });
}

/* ============================================================== 3. My appointments */

async function loadAppointments({ silent = false, keepFeedback = false } = {}) {
  const nid = $('#appts-nid').value.trim();
  const feedback = $('#appts-feedback');
  const table = $('#appts-table');
  if (!keepFeedback) clearFeedback(feedback);
  try {
    const list = await Api.getPatientAppointments(nid, { silent });
    if (!list.length) {
      table.hidden = true;
      if (!keepFeedback) showFeedback(feedback, 'ok', 'This patient has no appointments yet.');
      return;
    }
    table.hidden = false;
    table.querySelector('tbody').innerHTML = list.map((a) => {
      const cancelled = a.Status === 'Cancelled';
      return `<tr class="${cancelled ? 'is-cancelled' : ''}">
        <td class="num">${escapeHtml(a.Id)}</td>
        <td>${escapeHtml(formatDate(a.AppointmentDate))}</td>
        <td class="num">${escapeHtml(a.StartTime)}–${escapeHtml(a.EndTime)}</td>
        <td>${escapeHtml(a.DoctorName)}</td>
        <td>${escapeHtml(a.Department)}</td>
        <td><span class="badge ${cancelled ? 'cancelled' : 'confirmed'}">${escapeHtml(a.Status)}</span></td>
        <td class="notes" title="${escapeHtml(a.Notes)}">${escapeHtml(a.Notes || '—')}</td>
        <td>${cancelled ? '' : `<button type="button" class="btn btn-danger btn-sm" data-cancel="${escapeHtml(a.Id)}">Cancel</button>`}</td>
      </tr>`;
    }).join('');
  } catch (err) {
    table.hidden = true;
    reportError(feedback, err);
  }
}

function initAppointments() {
  $('#appts-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    const button = e.currentTarget.querySelector('button');
    setBusy(button, true);
    await loadAppointments();
    setBusy(button, false);
  });

  $('#appts-table').addEventListener('click', async (e) => {
    const btn = e.target.closest('[data-cancel]');
    if (!btn) return;
    const id = btn.dataset.cancel;
    if (!confirm(`Cancel appointment #${id}? The time slot will be released.`)) return;
    setBusy(btn, true);
    try {
      const appt = await Api.cancelAppointment(id);
      showFeedback($('#appts-feedback'), 'cancelled',
        `Appointment #${appt.Id} cancelled. The slot is free again and a cancellation event was published to Redis.`, 'CANCELLED');
      toast('cancelled', 'Appointment cancelled', `#${appt.Id} · ${appt.DoctorName}`);
      await loadAppointments({ silent: true, keepFeedback: true });
      if ($('#doctor-select').value === appt.DoctorId) {
        loadSlots({ keepSelection: true, highlightId: appt.AvailabilityId, silent: true });
      }
      Feed.refreshSoon();
    } catch (err) {
      reportError($('#appts-feedback'), err);
      setBusy(btn, false);
    }
  });
}

/* ============================================================== 4. Live Redis feed */

const Feed = {
  seen: new Set(),
  items: [],
  paused: false,
  firstLoad: true,
  timer: null,

  async refresh() {
    if (this.paused) return;
    try {
      const list = await Api.getRecentNotifications(15, { silent: true });
      const fresh = new Set(list.filter((n) => !this.seen.has(n.Id)).map((n) => n.Id));
      list.forEach((n) => this.seen.add(n.Id));
      this.items = list;
      this.render(this.firstLoad ? new Set() : fresh);
      this.firstLoad = false;
    } catch {
      /* connectivity is reflected by the status pills */
    }
  },

  refreshSoon() {
    setTimeout(() => this.refresh(), 700);
  },

  render(fresh) {
    const feed = $('#feed');
    if (!this.items.length) {
      feed.innerHTML = '<li class="empty-state">Waiting for events… book or cancel an appointment.</li>';
      return;
    }
    feed.innerHTML = this.items.map((n) => {
      let evt = null;
      try { evt = JSON.parse(n.MessagePayload); } catch { /* foreign payload */ }
      const kind = n.Channel.endsWith('confirmed') ? 'confirmed' : n.Channel.endsWith('cancelled') ? 'cancelled' : 'unknown';
      const received = new Date(n.ReceivedAt);
      const body = evt && evt.AppointmentId
        ? `<strong>${escapeHtml(evt.EventType)}</strong> · Appointment #${escapeHtml(evt.AppointmentId)}<br>
           ${escapeHtml(evt.PatientName)} → ${escapeHtml(evt.DoctorName)} <span class="muted">(${escapeHtml(evt.Department)})</span>`
        : `<strong>${escapeHtml(n.EventType)}</strong> · <code>${escapeHtml(n.MessagePayload)}</code>`;
      const meta = evt && evt.AppointmentTime
        ? `Slot ${escapeHtml(evt.AppointmentTime.replace('T', ' ').slice(0, 16))} · event ${escapeHtml(String(evt.EventId).slice(0, 8))}… · log #${escapeHtml(n.Id)}`
        : `log #${escapeHtml(n.Id)}`;
      return `<li class="feed-item ${kind}${fresh.has(n.Id) ? ' fresh' : ''}">
        <div class="feed-top"><span class="channel">${escapeHtml(n.Channel)}</span>
          <span class="feed-time" title="${escapeHtml(received.toISOString())}">${escapeHtml(relativeTime(received))}</span></div>
        <div class="feed-body">${body}</div>
        <div class="feed-meta">${meta}</div>
      </li>`;
    }).join('');
  },

  start() {
    clearInterval(this.timer);
    this.refresh();
    this.timer = setInterval(() => this.refresh(), FEED_INTERVAL_MS);
  },

  init() {
    $('#feed-pause').addEventListener('click', (e) => {
      this.paused = !this.paused;
      e.currentTarget.textContent = this.paused ? 'Resume' : 'Pause';
      $('#feed-live').classList.toggle('paused', this.paused);
      $('#feed-live').lastChild.textContent = this.paused ? 'Paused' : 'Live · every 4 s';
      if (!this.paused) this.refresh();
    });
    this.start();
  },
};

/* ============================================================== status & settings */

async function refreshStatus() {
  try {
    const res = await fetch(`${baseUrl()}/status`, { cache: 'no-store' });
    const status = await res.json();
    setPill('api', true);
    setPill('db', status.database?.connected === true);
    setPill('redis', status.redis?.connected === true);
    $('#status-db').title = `Database: ${status.database?.provider ?? '?'} (${status.database?.connected ? 'connected' : 'not connected'})`;
  } catch {
    setPill('api', false);
    setPill('db', null);
    setPill('redis', null);
  }
}

function initSettings() {
  const panel = $('#settings-panel');
  const toggle = $('#settings-toggle');
  const input = $('#backend-url');
  const syncLink = () => { $('#wsdl-link').href = `${soapUrl}?wsdl`; };

  input.value = soapUrl;
  syncLink();
  toggle.addEventListener('click', () => {
    panel.hidden = !panel.hidden;
    toggle.setAttribute('aria-expanded', String(!panel.hidden));
  });

  const reconnect = (url) => {
    soapUrl = url;
    input.value = url;
    syncLink();
    Feed.seen.clear();
    Feed.firstLoad = true;
    refreshStatus();
    loadDoctors();
    Feed.start();
    toast('ok', 'Backend updated', url);
  };

  $('#settings-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const url = input.value.trim();
    localStorage.setItem(STORAGE_KEY, url);
    reconnect(url);
  });
  $('#settings-reset').addEventListener('click', () => {
    localStorage.removeItem(STORAGE_KEY);
    reconnect(BACKEND_SOAP_URL);
  });
}

/* ============================================================== boot */

document.addEventListener('DOMContentLoaded', () => {
  Inspector.init();
  initSettings();
  initRegistration();
  initBooking();
  initAppointments();
  Feed.init();
  refreshStatus();
  loadDoctors();
  setInterval(refreshStatus, STATUS_INTERVAL_MS);
  setInterval(() => Feed.items.length && Feed.render(new Set()), 15000); // keep "x s ago" labels fresh
});
