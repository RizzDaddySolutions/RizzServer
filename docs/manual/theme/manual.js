// RizzServer manuals (HTML): the Print button, and the chapter being read highlighted in the side menu.
(function () {
  var print = document.querySelector('.print-btn');
  if (print) print.addEventListener('click', function () { window.print(); });
  var links = Array.prototype.slice.call(document.querySelectorAll('.side a'));
  var targets = links.map(function (a) { return document.getElementById(a.getAttribute('href').slice(1)); });
  function update() {
    var y = window.scrollY + 90;
    var current = -1;
    for (var i = 0; i < targets.length; i++) if (targets[i] && targets[i].getBoundingClientRect().top + window.scrollY <= y) current = i;
    links.forEach(function (a, i) { a.classList.toggle('active', i === current); });
  }
  window.addEventListener('scroll', function () { window.requestAnimationFrame(update); }, { passive: true });
  update();
})();
