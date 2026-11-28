// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Search filters apply as soon as they change. Without JavaScript the page shows an Apply button instead.
document.querySelectorAll('[data-autosubmit]').forEach(function (input) {
    input.addEventListener('change', function () {
        input.form.requestSubmit();
    });
});
