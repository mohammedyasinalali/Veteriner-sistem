// Site geneli JavaScript: Yukarı çık butonu ve galeri önizleme (lightbox).
(() => {
    const backToTop = document.getElementById('vkBackToTop');
    if (backToTop) {
        const toggleBackToTop = () => {
            if (window.scrollY > 360) {
                backToTop.classList.add('show');
            } else {
                backToTop.classList.remove('show');
            }
        };
        window.addEventListener('scroll', toggleBackToTop, { passive: true });
        toggleBackToTop();
        backToTop.addEventListener('click', () => {
            window.scrollTo({ top: 0, behavior: 'smooth' });
        });
    }

    const modalEl = document.getElementById('vkGalleryModal');
    const modalImg = document.getElementById('vkGalleryModalImg');
    const modalTitle = document.getElementById('vkGalleryModalLabel');
    if (modalEl && modalImg && modalTitle && typeof bootstrap !== 'undefined') {
        const modal = new bootstrap.Modal(modalEl);
        document.querySelectorAll('[data-vk-gallery-src]').forEach(btn => {
            btn.addEventListener('click', () => {
                const src = btn.getAttribute('data-vk-gallery-src') || '';
                const caption = btn.getAttribute('data-vk-gallery-caption') || 'Kliniğimizden Kareler';
                modalImg.src = src;
                modalImg.alt = caption;
                modalTitle.textContent = caption;
                modal.show();
            });
        });
    }
})();
