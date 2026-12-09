#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Booth;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public sealed class MainWindow : EditorWindow
    {
        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private ContentTab selectedTab;

        private readonly List<Item> _items = new();
        private readonly List<Item> _filteredItems = new();

        private Item? _selectedItem;


        private ListView _list = null!;
        private ToolbarSearchField _search = null!;
        private VisualElement _content = null!;
        private VisualElement _header = null!;
        private RemoteImage _cover = null!;
        private Label _title = null!;
        private VisualElement _tabs = null!;
        private ToolbarToggle _downloadablesTab = null!;
        private ToolbarToggle _descriptionTab = null!;
        private ScrollView _body = null!;

        private CancellationTokenSource? _tokenSource;

        [MenuItem("Tools/Libooth")]
        public static void ShowWindow()
        {
            GetWindow<MainWindow>("Libooth");
        }

        public void CreateGUI()
        {
            minSize = new Vector2(560, 360);
            rootVisualElement.Clear();

            if (uxml == null)
            {
                Debug.LogError("UXML is not assigned.");
                return;
            }

            uxml.CloneTree(rootVisualElement);

            _list = rootVisualElement.Q<ListView>("items");
            _search = rootVisualElement.Q<ToolbarSearchField>("search");
            _content = rootVisualElement.Q<VisualElement>("content");
            _header = rootVisualElement.Q<VisualElement>("header");
            _cover = rootVisualElement.Q<RemoteImage>("cover");
            _title = rootVisualElement.Q<Label>("title");
            _tabs = rootVisualElement.Q<VisualElement>("tabs");
            _body = rootVisualElement.Q<ScrollView>("body");
            _downloadablesTab = rootVisualElement.Q<ToolbarToggle>("downloadables-tab");
            _descriptionTab = rootVisualElement.Q<ToolbarToggle>("description-tab");

            _title.enableRichText = false;

            _list.makeItem = () =>
            {
                var row = new VisualElement();
                row.AddToClassList("item-row");

                var thumbnail = new RemoteImage
                {
                    name = "thumbnail"
                };
                thumbnail.AddToClassList("item-thumbnail");

                var name = new Label
                {
                    name = "name",
                    enableRichText = false
                };
                name.AddToClassList("item-name");

                row.Add(thumbnail);
                row.Add(name);
                return row;
            };

            _list.bindItem = (element, index) =>
            {
                var item = _filteredItems[index];
                element.Q<RemoteImage>("thumbnail").Source = item.ThumbnailUrl;
                element.Q<Label>("name").text = item.Name;
                element.tooltip = item.Name;
            };

            _list.unbindItem = (element, _) => { element.Q<RemoteImage>("thumbnail").Source = null; };

            _list.itemsSource = _filteredItems;
            _list.selectionChanged += selection =>
                SelectItem(selection.OfType<Item>().FirstOrDefault());

            _search.RegisterValueChangedCallback(_ => UpdateList());
            _downloadablesTab.RegisterValueChangedCallback(_ => SelectTab(ContentTab.Downloadables));
            _descriptionTab.RegisterValueChangedCallback(_ => SelectTab(ContentTab.Description));

            SelectTab(selectedTab);
            UpdateList();
        }

        public async Task RefreshItemsAsync(BoothClient client)
        {
            if (_list == null)
            {
                throw new InvalidOperationException("The window UI has not been initialized.");
            }
            
            _tokenSource?.Cancel();
            
            using var loading = new CancellationTokenSource();
            _tokenSource = loading;

            try
            {
                _items.Clear();
                UpdateList();

                await RefreshItemsAsync(client.GetItemsAsync, loading.Token);
                await RefreshItemsAsync(client.GetGiftItemsAsync, loading.Token);
                await RefreshItemsAsync(client.GetFreeItemsAsync, loading.Token);
            }
            catch (OperationCanceledException) when (loading.IsCancellationRequested)
            {
                // Cancellation is an expected outcome.
            }
            catch (Exception exception)
            {
                if (ReferenceEquals(_tokenSource, loading))
                {
                    Debug.LogException(exception);
                }
            }
            finally
            {
                if (ReferenceEquals(_tokenSource, loading))
                {
                    _tokenSource = null;
                }
            }
        }

        private async Task RefreshItemsAsync(
            Func<int, CancellationToken, Task<(Item[] Items, bool HasNextPage)>> source,
            CancellationToken cancellationToken)
        {
            for (var page = 1;; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var result = await source(page, cancellationToken);
                
                cancellationToken.ThrowIfCancellationRequested();

                var items = _items
                    .Concat(result.Items)
                    .GroupBy(item => item.Id)
                    .Select(group =>
                    {
                        var item = group.First();

                        var variations = group
                            .SelectMany(entry => entry.Variations)
                            .GroupBy(variation => variation.Id)
                            .Select(variations => new Variation(
                                variations.Key,
                                variations.First().Name,
                                variations
                                    .SelectMany(variation => variation.Downloadables)
                                    .GroupBy(downloadable => downloadable.Id)
                                    .Select(downloadables => downloadables.First())
                                    .ToArray()))
                            .ToArray();

                        return new Item(
                            item.Id,
                            item.Name,
                            item.Description,
                            item.Url,
                            item.ThumbnailUrl,
                            variations);
                    })
                    .ToArray();
                
                _items.Clear();
                _items.AddRange(items);
                UpdateList();

                if (!result.HasNextPage)
                {
                    break;
                }
            }
        }

        private void SelectTab(ContentTab tab)
        {
            selectedTab = tab;

            _downloadablesTab.SetValueWithoutNotify(tab == ContentTab.Downloadables);
            _descriptionTab.SetValueWithoutNotify(tab == ContentTab.Description);

            UpdateBody();
        }

        private void SelectItem(Item? item)
        {
            _selectedItem = item;

            var display = item == null ? DisplayStyle.None : DisplayStyle.Flex;

            _content.EnableInClassList("empty", item == null);

            _header.style.display = display;
            _tabs.style.display = display;
            _body.style.display = display;

            _cover.Source = item?.ThumbnailUrl;
            _title.text = item?.Name;
            _title.tooltip = item?.Name;

            UpdateBody();
        }

        private void UpdateList()
        {
            var selectedItemId = (_list.selectedItem as Item)?.Id;
            var searchQuery = _search.value.Trim();
            
            _list.SetSelectionWithoutNotify(Array.Empty<int>());
            _filteredItems.Clear();
            _filteredItems.AddRange(_items.Where(item =>
                item.Name.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0));
            
            _list.Rebuild();

            var index = _filteredItems.FindIndex(item => item.Id == selectedItemId);

            if (index >= 0)
            {
                _list.SetSelectionWithoutNotify(new[] { index });
                SelectItem(_filteredItems[index]);
            }
            else
            {
                SelectItem(null);
            }
        }

        private void UpdateBody()
        {
            _body.Clear();
            _body.scrollOffset = Vector2.zero;

            var item = _selectedItem;
            if (item == null)
            {
                return;
            }

            var tabContent = new VisualElement();
            tabContent.AddToClassList("tab-content");
            _body.Add(tabContent);

            switch (selectedTab)
            {
                case ContentTab.Downloadables:
                {
                    foreach (var variation in item.Variations)
                    {
                        if (variation.Downloadables.Count == 0)
                        {
                            continue;
                        }

                        var section = new Foldout()
                        {
                            text = string.IsNullOrWhiteSpace(variation.Name) ? "Downloadables" : variation.Name,
                            value = true
                        };
                        section.AddToClassList("variation");

                        foreach (var downloadable in variation.Downloadables)
                        {
                            var card = new Box();
                            card.AddToClassList("downloadable");

                            var name = new Label(downloadable.Name)
                            {
                                enableRichText = false
                            };
                            name.AddToClassList("downloadable-name");

                            card.Add(name);
                            section.Add(card);
                        }

                        tabContent.Add(section);
                    }

                    if (tabContent.childCount == 0)
                    {
                        tabContent.Add(new Label("No downloadable files were found."));
                    }

                    break;
                }

                case ContentTab.Description:
                {
                    var description = new Label(item.Description)
                    {
                        enableRichText = false
                    };
                    description.AddToClassList("description");
                    tabContent.Add(description);
                    break;
                }
                default:
                    throw new InvalidEnumArgumentException();
            }
        }

        private void OnDisable()
        {
            _tokenSource?.Cancel();
        }

        private enum ContentTab
        {
            Downloadables,
            Description,
        }
    }
}