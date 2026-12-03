window.Ew4CommanderRecords = class {
  constructor(rpc, portrait) {
    this.rpc = rpc;
    this.portrait = portrait;
    this.panel = document.getElementById('commander-records');
    this.settings = document.getElementById('settings');
    this.entry = document.getElementById('commander-records-open');
    this.closeButton = document.getElementById('commander-records-close');
    this.sort = document.getElementById('commander-records-sort');
    this.list = document.getElementById('commander-records-list');
    this.grid = document.getElementById('commander-records-grid');
    this.message = document.getElementById('commander-records-message');
    this.detail = document.getElementById('commander-records-detail');
    this.detailName = document.getElementById('commander-records-detail-name');
    this.detailPortrait = document.getElementById('commander-records-detail-portrait');
    this.values = this.detail.querySelectorAll('[data-record-value]');
    this.order = document.getElementById('commander-records-order');
    this.sortOptions = this.order.querySelectorAll('[data-record-sort]');
    this.sortField = '';
    this.entry.onclick = () => this.open();
    this.closeButton.onclick = () => this.close();
    this.sort.onclick = () => this.order.showModal();
    for (const sheet of [this.detail, this.order]) sheet.querySelector('.close-icon').onclick = () => sheet.close();
    for (const option of this.sortOptions) option.onclick = () => this.selectOrder(option);
    this.panel.addEventListener('keydown', event => {
      if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        this.close();
      } else if (event.key === 'Tab' && !this.detail.open && !this.order.open) {
        const last = this.list.hidden ? this.closeButton : this.grid.lastElementChild;
        if (event.shiftKey && document.activeElement === this.closeButton || !event.shiftKey && document.activeElement === last) {
          event.preventDefault();
          (event.shiftKey ? last : this.closeButton).focus();
        }
      }
    });
  }

  async open() {
    const request = {};
    this.request = request;
    this.panel.hidden = false;
    this.closeButton.focus();
    this.settings.classList.add('commander-records-open');
    this.list.hidden = true;
    this.sort.disabled = true;
    this.message.hidden = false;
    this.message.textContent = '正在读取将领档案…';
    try {
      const result = await this.rpc('commander-records');
      if (this.request !== request) return;
      this.entries = result.entries;
      this.sort.disabled = !this.entries.length;
      this.message.textContent = '暂无将领档案';
      this.render();
    } catch (error) {
      if (this.request === request) this.message.textContent = `无法读取将领档案：${error.message}`;
    }
  }

  render() {
    const field = this.sortField;
    const entries = [...this.entries];
    if (field) entries.sort((left, right) => right.stats[field] - left.stats[field]);
    const cards = entries.map(entry => {
      const card = document.createElement('button');
      card.type = 'button';
      card.className = 'commander-records-card';
      card.setAttribute('aria-haspopup', 'dialog');
      const portrait = this.portrait(entry.image);
      portrait.loading = 'lazy';
      const name = document.createElement('span');
      name.textContent = entry.name;
      card.append(portrait, name);
      card.onclick = () => this.showDetail(entry);
      return card;
    });
    this.grid.replaceChildren(...cards);
    this.list.hidden = !cards.length;
    this.list.scrollTop = 0;
    this.message.hidden = cards.length > 0;
  }

  showDetail(entry) {
    this.detailName.textContent = entry.name;
    this.detailPortrait.replaceChildren(this.portrait(entry.image));
    for (const value of this.values) value.textContent = entry.stats[value.dataset.recordValue];
    this.detail.showModal();
  }

  selectOrder(option) {
    this.sortField = option.dataset.recordSort;
    this.sort.textContent = `排序：${option.textContent}`;
    for (const button of this.sortOptions) button.setAttribute('aria-pressed', String(button === option));
    this.order.close();
    this.render();
  }

  close() {
    if (this.panel.hidden) return false;
    if (this.detail.open || this.order.open) {
      (this.detail.open ? this.detail : this.order).close();
      return true;
    }
    this.request = null;
    this.panel.hidden = true;
    this.settings.classList.remove('commander-records-open');
    this.entry.focus();
    return true;
  }
};
