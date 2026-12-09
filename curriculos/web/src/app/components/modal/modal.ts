import { Directive, ElementRef, OnDestroy, afterNextRender, inject } from '@angular/core';
import { Store } from '../../core/store';

/** Abre um <dialog> nativo como modal: foco preso, Esc e fundo escurecido vêm do navegador. */
@Directive({ selector: 'dialog[appModal]' })
export class Modal implements OnDestroy {
  private el = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  constructor() { afterNextRender(() => this.el.showModal()); }
  ngOnDestroy() { if (this.el.open) this.el.close(); }
}

/** Fecha com a animação de saída pelo mesmo caminho da entrada. */
export function closeModal(store: Store, host: ElementRef<HTMLElement>) {
  const current = store.modal();
  host.nativeElement.querySelector('dialog')?.close();
  setTimeout(() => { if (store.modal() === current) store.modal.set(null); }, 220);
}
