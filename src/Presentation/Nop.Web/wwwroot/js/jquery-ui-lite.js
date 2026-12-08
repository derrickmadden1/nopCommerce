/*!
 * Lightweight jQuery UI drop-in for nopCommerce storefront (dialog + autocomplete only).
 * Replaces the 249 KiB jquery-ui.min.js on pages that do not use slider, datepicker, or tabs.
 */
(function ($) {
    'use strict';

    if (!$) return;

    // -------------------------------------------------------------------------
    // Dialog widget ($.fn.dialog)
    // -------------------------------------------------------------------------
    function DialogInstance($el, options) {
        this.$el = $el;
        this.options = $.extend({
            autoOpen: true,
            modal: false,
            width: 350,
            maxHeight: null,
            title: null,
            close: null
        }, options);
        this.isOpen = false;
        this._origParent = $el.parent();
        this._origTitleAttr = $el.attr('title');
        this._origDisplay = $el[0].style.display;
        this._ns = '.uiDialogLite' + Math.random().toString(36).slice(2);
        this._build();
        if (this.options.autoOpen) {
            this.open();
        }
    }

    DialogInstance.prototype._build = function () {
        var self = this;
        var titleText = this.options.title != null ? this.options.title : (this._origTitleAttr || '');

        if (this._origTitleAttr) {
            this.$el.removeAttr('title');
        }

        this.$wrapper = $('<div class="ui-dialog ui-widget ui-widget-content ui-front" role="dialog" tabindex="-1"></div>')
            .css({
                display: 'none',
                position: 'fixed',
                top: '50%',
                left: '50%',
                transform: 'translate(-50%, -50%)'
            });

        this.$titlebar = $('<div class="ui-dialog-titlebar ui-widget-header"></div>');
        this.$title = $('<span class="ui-dialog-title"></span>').text(titleText);
        this.$closeBtn = $('<button type="button" class="ui-dialog-titlebar-close" title="Close" aria-label="Close"></button>')
            .on('click' + this._ns, function (e) {
                e.preventDefault();
                self.close(e);
            });

        this.$titlebar.append(this.$title, this.$closeBtn);
        this.$el.addClass('ui-dialog-content ui-widget-content');
        this.$wrapper.append(this.$titlebar, this.$el);
        this.$wrapper.appendTo(document.body);

        this._applyDimensions();
    };

    DialogInstance.prototype._applyDimensions = function () {
        if (this.options.width && this.options.width !== 'auto') {
            this.$wrapper.css('width', typeof this.options.width === 'number' ? this.options.width + 'px' : this.options.width);
        }
        if (this.options.maxHeight) {
            this.$el.css('max-height', typeof this.options.maxHeight === 'number' ? this.options.maxHeight + 'px' : this.options.maxHeight);
        }
        if (this.options.title != null) {
            this.$title.text(this.options.title);
        }
    };

    DialogInstance.prototype.updateOptions = function (options) {
        $.extend(this.options, options || {});
        this._applyDimensions();
    };

    DialogInstance.prototype.open = function () {
        var self = this;
        if (this.options.modal && !this.$overlay) {
            this.$overlay = $('<div class="ui-widget-overlay ui-front"></div>')
                .on('click' + this._ns, function (e) {
                    self.close(e);
                })
                .appendTo(document.body);
        }
        if (this.$overlay) {
            this.$overlay.toggle(!!this.options.modal);
        }
        this.$el.show();
        this.$wrapper.attr('aria-modal', this.options.modal ? 'true' : 'false').show();
        this.isOpen = true;

        $(document).off('keydown' + this._ns).on('keydown' + this._ns, function (e) {
            if (e.key === 'Escape' || e.keyCode === 27) {
                self.close(e);
            }
        });
    };

    DialogInstance.prototype.close = function (event) {
        if (!this.isOpen) return;
        this.isOpen = false;
        this.$wrapper.hide();
        if (this.$overlay) {
            this.$overlay.hide();
        }
        $(document).off('keydown' + this._ns);
        if (typeof this.options.close === 'function') {
            this.options.close.call(this.$el[0], event || $.Event('dialogclose'), {});
        }
    };

    DialogInstance.prototype.destroy = function () {
        this.isOpen = false;
        $(document).off('keydown' + this._ns);
        if (this.$overlay) {
            this.$overlay.remove();
            this.$overlay = null;
        }
        this.$el.removeClass('ui-dialog-content ui-widget-content');
        this.$el[0].style.display = this._origDisplay;
        if (this._origTitleAttr) {
            this.$el.attr('title', this._origTitleAttr);
        }
        if (this._origParent && this._origParent.length && $.contains(document.documentElement, this._origParent[0])) {
            this.$el.appendTo(this._origParent);
        } else {
            this.$el.detach();
        }
        this.$wrapper.remove();
        this.$el.removeData('ui-dialog');
    };

    if (!$.fn.dialog) {
        $.fn.dialog = function (methodOrOptions) {
            if (methodOrOptions === 'isOpen') {
                var inst = this.first().data('ui-dialog');
                return !!(inst && inst.isOpen);
            }
            return this.each(function () {
                var $el = $(this);
                var inst = $el.data('ui-dialog');
                if (typeof methodOrOptions === 'string') {
                    if (!inst) return;
                    if (methodOrOptions === 'open') inst.open();
                    else if (methodOrOptions === 'close') inst.close();
                    else if (methodOrOptions === 'destroy') inst.destroy();
                } else {
                    if (!inst) {
                        inst = new DialogInstance($el, methodOrOptions);
                        $el.data('ui-dialog', inst);
                    } else {
                        inst.updateOptions(methodOrOptions);
                        if (!methodOrOptions || methodOrOptions.autoOpen !== false) {
                            inst.open();
                        }
                    }
                }
            });
        };
    }

    // -------------------------------------------------------------------------
    // Autocomplete widget ($.fn.autocomplete)
    // -------------------------------------------------------------------------
    function AutocompleteInstance($input, options) {
        this.$input = $input;
        this.options = $.extend({
            delay: 300,
            minLength: 1,
            source: null,
            appendTo: null,
            select: null,
            open: null,
            close: null
        }, options);
        this._timer = null;
        this._requestId = 0;
        this._activeIndex = -1;
        this._isOpen = false;
        this._ns = '.uiAutocompleteLite' + Math.random().toString(36).slice(2);
        this._build();
        this._bindEvents();
    }

    AutocompleteInstance.prototype._build = function () {
        var $container = this.options.appendTo ? $(this.options.appendTo).first() : $(document.body);
        if (!$container.length) $container = $(document.body);
        this.$container = $container;

        if ($container[0] !== document.body && $container.css('position') === 'static') {
            $container.css('position', 'relative');
        }

        this.$menu = $('<ul class="ui-autocomplete ui-front ui-menu ui-widget ui-widget-content" role="listbox"></ul>')
            .css({ display: 'none', position: 'absolute' })
            .appendTo($container);
    };

    AutocompleteInstance.prototype._renderItem = function (ul, item) {
        var label = typeof item === 'string' ? item : (item.label != null ? item.label : item.value);
        return $('<li class="ui-menu-item"></li>')
            .data('ui-autocomplete-item', item)
            .append($('<div class="ui-menu-item-wrapper"></div>').text(label))
            .appendTo(ul);
    };

    AutocompleteInstance.prototype._bindEvents = function () {
        var self = this;

        this.$input
            .attr('autocomplete', 'off')
            .on('input' + this._ns, function () {
                self._scheduleSearch(self.$input.val());
            })
            .on('keydown' + this._ns, function (e) {
                var key = e.key || e.keyCode;
                if (!self._isOpen) {
                    if (key === 'ArrowDown' || key === 40) {
                        self.search(self.$input.val());
                    }
                    return;
                }
                var $items = self.$menu.children('li');
                if (key === 'ArrowDown' || key === 40) {
                    e.preventDefault();
                    self._setActive($items, self._activeIndex + 1 >= $items.length ? 0 : self._activeIndex + 1);
                } else if (key === 'ArrowUp' || key === 38) {
                    e.preventDefault();
                    self._setActive($items, self._activeIndex <= 0 ? $items.length - 1 : self._activeIndex - 1);
                } else if (key === 'Enter' || key === 13) {
                    if (self._activeIndex >= 0 && $items.eq(self._activeIndex).length) {
                        e.preventDefault();
                        self._selectLi($items.eq(self._activeIndex), e);
                    }
                } else if (key === 'Escape' || key === 27) {
                    e.preventDefault();
                    self.close(e);
                }
            });

        this.$menu.on('mousedown' + this._ns, 'li', function (e) {
            // Prevent input blur before click handler fires
            if (!$(e.target).closest('.search-box-remove').length) {
                e.preventDefault();
            }
        }).on('click' + this._ns, 'li', function (e) {
            if (e.isDefaultPrevented() || $(e.target).closest('.search-box-remove').length) {
                return;
            }
            var $li = $(this);
            var item = $li.data('item.autocomplete') || $li.data('ui-autocomplete-item');
            if (item) {
                e.preventDefault();
                self._selectLi($li, e);
            } else {
                // Allow native navigation for appended footer links (e.g. "See all results")
                self.close(e);
            }
        });

        $(document).on('mousedown' + this._ns, function (e) {
            if (!self._isOpen) return;
            if (!self.$input.is(e.target) && !self.$menu.is(e.target) && !self.$menu.has(e.target).length) {
                self.close(e);
            }
        });
    };

    AutocompleteInstance.prototype._setActive = function ($items, index) {
        $items.find('.ui-state-active').removeClass('ui-state-active');
        $items.removeClass('ui-state-active');
        this._activeIndex = index;
        if (index >= 0 && index < $items.length) {
            $items.eq(index).addClass('ui-state-active');
        }
    };

    AutocompleteInstance.prototype._selectLi = function ($li, event) {
        var item = $li.data('item.autocomplete') || $li.data('ui-autocomplete-item');
        if (!item) {
            var $link = $li.find('a[href]').first();
            if ($link.length) {
                window.location.href = $link.attr('href');
            }
            this.close(event);
            return;
        }
        var result = true;
        if (typeof this.options.select === 'function') {
            result = this.options.select.call(this.$input[0], event || $.Event('autocompleteselect'), { item: item });
        }
        if (result !== false) {
            this.$input.val(item.value != null ? item.value : (item.label || ''));
        }
        this.close(event);
    };

    AutocompleteInstance.prototype._scheduleSearch = function (term) {
        var self = this;
        clearTimeout(this._timer);
        this._timer = setTimeout(function () {
            self.search(term);
        }, this.options.delay);
    };

    AutocompleteInstance.prototype.search = function (value) {
        var self = this;
        clearTimeout(this._timer);
        var term = value != null ? String(value) : String(this.$input.val() || '');
        if (term.length < this.options.minLength) {
            this.close();
            return;
        }
        if (typeof this.options.source !== 'function') return;

        var reqId = ++this._requestId;
        this.options.source({ term: term }, function (items) {
            if (reqId !== self._requestId) return;
            self._renderMenu(items);
        });
    };

    AutocompleteInstance.prototype._renderMenu = function (items) {
        this.$menu.empty();
        this._activeIndex = -1;
        if (!items || !items.length) {
            this.close();
            return;
        }
        for (var i = 0; i < items.length; i++) {
            this._renderItem(this.$menu, items[i]);
        }
        this._positionMenu();
        this.$menu.show();
        this._isOpen = true;
        if (typeof this.options.open === 'function') {
            this.options.open.call(this.$input[0], $.Event('autocompleteopen'), {});
        }
    };

    AutocompleteInstance.prototype._positionMenu = function () {
        var inputEl = this.$input[0];
        var width = this.$input.outerWidth();
        if (this.$container[0] === document.body) {
            var off = this.$input.offset();
            this.$menu.css({
                top: (off.top + this.$input.outerHeight()) + 'px',
                left: off.left + 'px',
                minWidth: width + 'px'
            });
        } else {
            var inputRect = inputEl.getBoundingClientRect();
            var containerRect = this.$container[0].getBoundingClientRect();
            this.$menu.css({
                top: (inputRect.bottom - containerRect.top) + 'px',
                left: (inputRect.left - containerRect.left) + 'px',
                minWidth: width + 'px'
            });
        }
    };

    AutocompleteInstance.prototype.close = function (event) {
        if (!this._isOpen) return;
        this._isOpen = false;
        this._activeIndex = -1;
        this.$menu.hide();
        if (typeof this.options.close === 'function') {
            this.options.close.call(this.$input[0], event || $.Event('autocompleteclose'), {});
        }
    };

    AutocompleteInstance.prototype.destroy = function () {
        clearTimeout(this._timer);
        this.$input.off(this._ns);
        this.$menu.off(this._ns).remove();
        $(document).off(this._ns);
        this.$input.removeData('ui-autocomplete');
    };

    if (!$.fn.autocomplete) {
        $.fn.autocomplete = function (methodOrOptions, arg) {
            return this.each(function () {
                var $el = $(this);
                var inst = $el.data('ui-autocomplete');
                if (typeof methodOrOptions === 'string') {
                    if (!inst) return;
                    if (methodOrOptions === 'search') inst.search(arg);
                    else if (methodOrOptions === 'close') inst.close();
                    else if (methodOrOptions === 'destroy') inst.destroy();
                } else {
                    if (inst) inst.destroy();
                    inst = new AutocompleteInstance($el, methodOrOptions);
                    $el.data('ui-autocomplete', inst);
                }
            });
        };
    }
})(window.jQuery);
