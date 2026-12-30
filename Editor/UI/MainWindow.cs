#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Booth;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Button = UnityEngine.UIElements.Button;
using Image = UnityEngine.UIElements.Image;
using Label = UnityEngine.UIElements.Label;
using Login = Libooth.Editor.Native.Login;

namespace Libooth.Editor.UI
{
    public sealed class MainWindow : EditorWindow
    {
        private static readonly SemaphoreSlim UserStatesSemaphore = new(1, 1);

        private static List<UserState>? _userStates;

        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private Texture2D? cachedIcon;

        private VisualElement _loginContainer = null!;
        private Button _loginButton = null!;
        private TwoPaneSplitView _layoutContainer = null!;
        private ToolbarMenu _userToolbarMenu = null!;
        private RemoteImage _userAvatarImage = null!;
        private Label _userNameLabel = null!;
        private ToolbarSearchField _searchField = null!;
        private ListView _itemListView = null!;
        private VisualElement _contentContainer = null!;
        private AmbientBackground _ambientBackground = null!;
        private RemoteImage _coverImage = null!;
        private Label _titleLabel = null!;
        private VisualElement _shopContainer = null!;
        private RemoteImage _shopIconImage = null!;
        private Label _shopNameLabel = null!;
        private ToolbarToggle _downloadablesTab = null!;
        private ToolbarToggle _descriptionTab = null!;
        private ScrollView _bodyScrollView = null!;

        private UserState? _selectedUserState;
        private Item? _selectedItem;
        private ContentTab _selectedContentTab;

        private readonly List<Item?> _visibleItems = new();

        [MenuItem("Tools/Libooth")]
        private static void ShowWindow()
        {
            GetWindow<MainWindow>("Libooth");
        }

        [Shortcut(
            "Libooth/Focus Search Field",
            typeof(MainWindow),
            KeyCode.F,
            ShortcutModifiers.Action)]
        private static void FocusSearchField(ShortcutArguments arguments)
        {
            var window = (MainWindow)arguments.context;

            if (window._selectedUserState != null)
            {
                window._searchField.Q<TextField>().Focus();
            }
        }

        private static async Task OnLoginButtonClickedAsync()
        {
            try
            {
                if (Login.IsInProgress)
                {
                    return;
                }

                var id = await Login.LoginAsync();

                if (id == null)
                {
                    return;
                }

                await LoadUserStatesAsync(reload: true);

                foreach (var window in Resources.FindObjectsOfTypeAll<MainWindow>())
                {
                    if (window._userToolbarMenu?.panel == null)
                    {
                        continue;
                    }

                    var userState = _userStates!.FirstOrDefault(userState => userState.User.Id == id)
                                    ?? _userStates!.FirstOrDefault();

                    window.SelectUserState(userState);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);

                EditorUtility.DisplayDialog(
                    L10n.Tr("Login failed"),
                    L10n.Tr("Could not complete the login. See the Console for details."),
                    L10n.Tr("OK"));
            }
        }

        private async Task OnLogoutButtonClickedAsync()
        {
            if (_selectedUserState is not { } selectedUserState)
            {
                return;
            }

            var selectedUserId = selectedUserState.User.Id;

            await UserStatesSemaphore.WaitAsync();

            try
            {
                await LoginStore.Local.RemoveLoginAsync(selectedUserId);

                if (_userStates != null)
                {
                    foreach (var userState in _userStates
                                 .Where(userState => userState.User.Id == selectedUserId))
                    {
                        userState.CancelItemLoadingTask();
                    }

                    _userStates.RemoveAll(userState => userState.User.Id == selectedUserId);
                }

                foreach (var window in Resources.FindObjectsOfTypeAll<MainWindow>())
                {
                    if (window._userToolbarMenu?.panel == null)
                    {
                        continue;
                    }

                    if (window._selectedUserState?.User.Id == selectedUserId)
                    {
                        window.SelectUserState(_userStates?.FirstOrDefault());
                    }
                    else
                    {
                        window.UpdateUserToolbarMenu();
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);

                EditorUtility.DisplayDialog(
                    L10n.Tr("Logout failed"),
                    L10n.Tr("Could not remove the saved login. See the Console for details."),
                    L10n.Tr("OK"));
            }
            finally
            {
                UserStatesSemaphore.Release();
            }
        }

        private static async Task LoadUserStatesAsync(
            CancellationToken cancellationToken = default,
            bool reload = false)
        {
            await UserStatesSemaphore.WaitAsync(cancellationToken);

            try
            {
                if (_userStates != null && !reload)
                {
                    return;
                }

                var logins = await LoginStore.Local.GetLoginsAsync();

                cancellationToken.ThrowIfCancellationRequested();

                var userStates = new List<UserState>();

                foreach (var (id, cookieContainer) in logins)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        using var httpClient = new HttpClient(new HttpClientHandler
                        {
                            CookieContainer = cookieContainer
                        });

                        var client = new BoothClient(httpClient);
                        var user = await client.GetCurrentUserAsync(cancellationToken);

                        cancellationToken.ThrowIfCancellationRequested();

                        if (user.Id != id)
                        {
                            throw new InvalidOperationException(
                                "The saved login does not match its user ID.");
                        }

                        userStates.Add(new UserState(
                            user,
                            cookieContainer));
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (_userStates != null)
                {
                    foreach (var userState in _userStates)
                    {
                        userState.CancelItemLoadingTask();
                    }
                }

                _userStates = userStates;
            }
            finally
            {
                UserStatesSemaphore.Release();
            }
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
            rootVisualElement.LocalizeTextElements();

            _loginContainer = rootVisualElement.Q<VisualElement>("login");
            _loginButton = rootVisualElement.Q<Button>("login-button");
            _layoutContainer = rootVisualElement.Q<TwoPaneSplitView>("layout");
            _userToolbarMenu = rootVisualElement.Q<ToolbarMenu>("user");
            _userAvatarImage = rootVisualElement.Q<RemoteImage>("user-avatar");
            _userNameLabel = rootVisualElement.Q<Label>("user-name");
            _searchField = rootVisualElement.Q<ToolbarSearchField>("search");
            _itemListView = rootVisualElement.Q<ListView>("items");
            _contentContainer = rootVisualElement.Q<VisualElement>("content");
            _ambientBackground = rootVisualElement.Q<AmbientBackground>("glow");
            _coverImage = rootVisualElement.Q<RemoteImage>("cover");
            _titleLabel = rootVisualElement.Q<Label>("title");
            _shopContainer = rootVisualElement.Q<VisualElement>("shop");
            _shopIconImage = rootVisualElement.Q<RemoteImage>("shop-icon");
            _shopNameLabel = rootVisualElement.Q<Label>("shop-name");
            _downloadablesTab = rootVisualElement.Q<ToolbarToggle>("downloadables-tab");
            _descriptionTab = rootVisualElement.Q<ToolbarToggle>("description-tab");
            _bodyScrollView = rootVisualElement.Q<ScrollView>("body");

            _loginButton.clicked += () => _ = OnLoginButtonClickedAsync();

            _userToolbarMenu.Insert(0, _userAvatarImage);

            _userToolbarMenu.Insert(1, _userNameLabel);

            _searchField.RegisterValueChangedCallback(_ => UpdateItemListView());

            _itemListView.makeItem = () =>
            {
                var itemContainer = new VisualElement();
                itemContainer.AddToClassList("sidebar-item");
                itemContainer.Add(new RemoteImage { name = "thumbnail" });
                itemContainer.Add(new Label { name = "name", enableRichText = false });

                var loadingIndicator = new VisualElement();
                loadingIndicator.AddToClassList("loading-indicator");
                loadingIndicator.Add(new LoadingSpinner { name = "loading-icon" });
                loadingIndicator.Add(new Label(L10n.Tr("Loading...")));
                itemContainer.Add(loadingIndicator);

                return itemContainer;
            };

            _itemListView.bindItem = (element, index) =>
            {
                var item = _itemListView.itemsSource[index] as Item;
                element.EnableInClassList("loading", item == null);
                element.Q<LoadingSpinner>().IsSpinning = item == null;
                element.Q<RemoteImage>("thumbnail").Source = item?.ThumbnailUrl;
                element.Q<Label>("name").text = item?.Name ?? "";
                element.tooltip = item?.Name ?? "";
            };

            _itemListView.unbindItem = (element, _) => { element.Q<LoadingSpinner>().IsSpinning = false; };

            _itemListView.selectionChanged += selection =>
            {
                if (_itemListView is { selectedIndex: >= 0, selectedItem: null })
                {
                    var index = _selectedItem == null ? -1 : _visibleItems.IndexOf(_selectedItem);
                    _itemListView.SetSelectionWithoutNotify(index >= 0 ? new[] { index } : Array.Empty<int>());
                    return;
                }

                SelectItem(selection.OfType<Item>().FirstOrDefault());
            };

            _coverImage.ImageChanged += texture => { _ambientBackground.Source = texture; };

            _titleLabel.AddManipulator(new Clickable(() =>
            {
                if (_selectedItem is { } item)
                {
                    Application.OpenURL(item.Url.AbsoluteUri);
                }
            }));

            _shopNameLabel.AddManipulator(new Clickable(() =>
            {
                if (_selectedItem?.Shop.Url is { } shopUrl)
                {
                    Application.OpenURL(shopUrl.AbsoluteUri);
                }
            }));

            _downloadablesTab.RegisterValueChangedCallback(_ => SelectContentTab(ContentTab.Downloadables));

            _descriptionTab.RegisterValueChangedCallback(_ => SelectContentTab(ContentTab.Description));

            SelectContentTab(_selectedContentTab);
            OnLoginStateChanged();

            _ = InitializeUsersAsync();

            return;

            async Task InitializeUsersAsync()
            {
                try
                {
                    if (_userStates == null)
                    {
                        await LoadUserStatesAsync();
                    }

                    if (this == null || _userToolbarMenu?.panel == null)
                    {
                        return;
                    }

                    var selectedUserId = _selectedUserState?.User.Id;

                    var userState = _userStates.FirstOrDefault(userState => userState.User.Id == selectedUserId)
                                    ?? _userStates.FirstOrDefault();

                    SelectUserState(userState);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);

                    EditorUtility.DisplayDialog(
                        L10n.Tr("Loading failed"),
                        L10n.Tr("Could not load the saved users. See the Console for details."),
                        L10n.Tr("OK"));
                }
            }
        }

        private void OnEnable()
        {
            DownloadCache.Local.Changed += OnDownloadCacheChanged;
            Login.StateChanged += OnLoginStateChanged;
        }

        private void OnDisable()
        {
            DownloadCache.Local.Changed -= OnDownloadCacheChanged;
            Login.StateChanged -= OnLoginStateChanged;

            if (_selectedUserState is { } selectedUserState)
            {
                selectedUserState.ItemsChanged -= UpdateItemListView;
            }
        }

        private void OnFocus()
        {
            OnDownloadCacheChanged();
        }

        private void OnDownloadCacheChanged()
        {
            if (_bodyScrollView is { } bodyScrollView)
            {
                bodyScrollView.Query<Box>(className: "downloadable")
                    .ForEach(downloadableBox =>
                    {
                        downloadableBox.EnableInClassList(
                            "cached",
                            DownloadCache.Local.IsCached((string)downloadableBox.userData));
                    });
            }
        }

        private void OnLoginStateChanged()
        {
            if (_loginButton?.panel == null ||
                _userToolbarMenu?.panel == null)
            {
                return;
            }

            var canLogin = !Login.IsInProgress;

            _loginButton.SetEnabled(canLogin);
            _userToolbarMenu.SetEnabled(canLogin);
        }

        private async Task OnOpenButtonClickedAsync(Downloadable downloadable)
        {
            if (_selectedUserState is not { } selectedUserState ||
                _selectedItem is not { } selectedItem)
            {
                return;
            }

            try
            {
                var existingWindow = Resources.FindObjectsOfTypeAll<DownloadableWindow>()
                    .FirstOrDefault(window => window.Downloadable?.Id == downloadable.Id);

                if (existingWindow != null)
                {
                    existingWindow.Focus();
                    return;
                }

                using var httpClient = new HttpClient(new HttpClientHandler
                {
                    CookieContainer = selectedUserState.CookieContainer
                });

                var window = CreateInstance<DownloadableWindow>();

                window.ShowUtility();
                window.position = new Rect(
                    position.center.x - 190,
                    position.center.y - 260,
                    380,
                    520);

                window.rootVisualElement.schedule.Execute(() =>
                {
                    if (window != null)
                    {
                        window.rootVisualElement.Q<Button>("close")?.Focus();
                    }
                });

                await window.LoadDownloadableAsync(
                    new BoothClient(httpClient),
                    downloadable,
                    selectedItem.ThumbnailUrl);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);

                EditorUtility.DisplayDialog(
                    L10n.Tr("Open failed"),
                    L10n.Tr("Could not open this file. See the Console for details."),
                    L10n.Tr("OK"));
            }
        }

        private static void OnClearAllCachesClicked()
        {
            if (!EditorUtility.DisplayDialog(
                    L10n.Tr("Clear all caches"),
                    L10n.Tr("Delete cached downloads for all users? Imported assets will be kept."),
                    L10n.Tr("Clear all caches"),
                    L10n.Tr("Cancel")))
            {
                return;
            }

            try
            {
                DownloadCache.Local.ClearAllCaches();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog(
                    L10n.Tr("Clear cache failed"),
                    L10n.Tr("Could not delete all cached files. See the Console for details."),
                    L10n.Tr("OK"));
            }
        }

        private void UpdateUserToolbarMenu()
        {
            var selectedUser = _selectedUserState?.User;

            _userAvatarImage.Source = selectedUser?.IconUrl;
            _userAvatarImage.style.display = selectedUser?.IconUrl == null
                ? DisplayStyle.None
                : DisplayStyle.Flex;

            _userNameLabel.text = selectedUser?.Name ?? L10n.Tr("Select user");

            var dropdownMenu = _userToolbarMenu.menu;

            dropdownMenu.MenuItems().Clear();

            if (_userStates != null)
            {
                foreach (var userState in _userStates)
                {
                    dropdownMenu.AppendAction(
                        userState.User.Name,
                        _ => SelectUserState(userState),
                        _ => ReferenceEquals(_selectedUserState, userState)
                            ? DropdownMenuAction.Status.Checked
                            : DropdownMenuAction.Status.Normal);
                }

                if (_userStates.Count > 0)
                {
                    dropdownMenu.AppendSeparator();
                }
            }

            dropdownMenu.AppendAction(
                L10n.Tr("Reload"),
                action =>
                {
                    if (_selectedUserState is { } userState)
                    {
                        _searchField.value = "";
                        _ = userState.ReloadItemsAsync();
                    }
                },
                _ => _selectedUserState == null
                    ? DropdownMenuAction.Status.Disabled
                    : DropdownMenuAction.Status.Normal);

            dropdownMenu.AppendAction(
                L10n.Tr("Clear all caches"),
                _ => OnClearAllCachesClicked());

            dropdownMenu.AppendSeparator();

            dropdownMenu.AppendAction(
                L10n.Tr("Add user"),
                action => { _ = OnLoginButtonClickedAsync(); });

            dropdownMenu.AppendAction(
                L10n.Tr("Log out"),
                action => { _ = OnLogoutButtonClickedAsync(); },
                _ => _selectedUserState == null
                    ? DropdownMenuAction.Status.Disabled
                    : DropdownMenuAction.Status.Normal);
        }

        private void UpdateItemListView()
        {
            var selectedItemId = _selectedItem?.Id;
            var searchQuery = _searchField.value.Trim();
            var items = _selectedUserState?.Items ?? Array.Empty<Item>();
            var isLoading = _selectedUserState?.IsLoading == true;

            _visibleItems.Clear();
            _visibleItems.AddRange(items.Where(item =>
                item.Name.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.Shop.Name.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0));

            if (isLoading)
            {
                _visibleItems.Add(null);
            }

            if (!ReferenceEquals(_itemListView.itemsSource, _visibleItems))
            {
                _itemListView.itemsSource = _visibleItems;
            }
            else
            {
                _itemListView.RefreshItems();
            }

            var selectedItemIndex = _visibleItems.FindIndex(item =>
                item?.Id == selectedItemId);

            switch (selectedItemIndex)
            {
                case >= 0 when _itemListView.selectedIndex != selectedItemIndex:
                    _itemListView.SetSelectionWithoutNotify(new[] { selectedItemIndex });
                    break;
                case < 0 when _itemListView.selectedIndex >= 0:
                    _itemListView.SetSelectionWithoutNotify(Array.Empty<int>());
                    break;
            }

            var selectedItem = selectedItemIndex >= 0
                ? _visibleItems[selectedItemIndex]
                : null;

            if (!ReferenceEquals(_selectedItem, selectedItem))
            {
                SelectItem(selectedItem);
            }
        }

        private void UpdateBodyScrollView()
        {
            _bodyScrollView.Clear();
            _bodyScrollView.scrollOffset = Vector2.zero;

            var selectedItem = _selectedItem;
            if (selectedItem == null)
            {
                return;
            }

            switch (_selectedContentTab)
            {
                case ContentTab.Downloadables:
                    foreach (var variation in selectedItem.Variations)
                    {
                        if (variation.Downloadables.Count == 0)
                        {
                            continue;
                        }

                        var variationFoldout = new Foldout
                        {
                            text = string.IsNullOrWhiteSpace(variation.Name)
                                ? L10n.Tr("Downloadable")
                                : variation.Name,
                            value = true
                        };
                        variationFoldout.AddToClassList("variation");

                        foreach (var downloadable in variation.Downloadables)
                        {
                            var downloadableBox = new Box
                            {
                                userData = downloadable.Id
                            };
                            downloadableBox.AddToClassList("downloadable");
                            downloadableBox.EnableInClassList(
                                "cached",
                                DownloadCache.Local.IsCached(downloadable.Id));

                            var nameLabel = new Label(downloadable.Name)
                            {
                                enableRichText = false
                            };
                            nameLabel.AddToClassList("downloadable-name");

                            var cachedIconImage = new Image
                            {
                                image = cachedIcon,
                                tooltip = L10n.Tr("Downloaded"),
                                scaleMode = ScaleMode.ScaleToFit,
                                pickingMode = PickingMode.Ignore
                            };
                            cachedIconImage.AddToClassList("downloadable-cached-icon");

                            var clearButton = new Button(() =>
                            {
                                try
                                {
                                    DownloadCache.Local.ClearCache(downloadable.Id);
                                }
                                catch (Exception exception)
                                {
                                    Debug.LogException(exception);

                                    EditorUtility.DisplayDialog(
                                        L10n.Tr("Clear cache failed"),
                                        L10n.Tr("Could not delete the cached file. See the Console for details."),
                                        L10n.Tr("OK"));
                                }
                            })
                            {
                                text = L10n.Tr("Clear cache")
                            };
                            clearButton.AddToClassList("clear-cache-button");

                            var openButton = new IconButton(() => { _ = OnOpenButtonClickedAsync(downloadable); })
                            {
                                icon = IconButton.Icon.PackageOpen,
                                text = L10n.Tr("Open")
                            };
                            openButton.AddToClassList("open-button");

                            downloadableBox.Add(nameLabel);
                            downloadableBox.Add(cachedIconImage);
                            downloadableBox.Add(clearButton);
                            downloadableBox.Add(openButton);

                            variationFoldout.Add(downloadableBox);
                        }

                        _bodyScrollView.Add(variationFoldout);
                    }

                    if (_bodyScrollView.contentContainer.childCount == 0)
                    {
                        _bodyScrollView.Add(new Label(
                            L10n.Tr("No downloadable files were found.")));
                    }

                    break;

                case ContentTab.Description:
                    var descriptionLabel = new Label(selectedItem.Description)
                    {
                        selection = { isSelectable = true }
                    };
                    descriptionLabel.AddToClassList("description");

                    _bodyScrollView.Add(descriptionLabel);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Unknown content tab {_selectedContentTab}");
            }
        }

        private void SelectUserState(UserState? userState)
        {
            var isSelectionChanged = !ReferenceEquals(_selectedUserState, userState);

            if (_selectedUserState is { } previousUserState)
            {
                previousUserState.ItemsChanged -= UpdateItemListView;

                if (!ReferenceEquals(previousUserState, userState))
                {
                    previousUserState.CancelItemLoadingTask();
                }
            }

            _selectedUserState = userState;

            if (isSelectionChanged && userState != null)
            {
                if (_userStates != null)
                {
                    _userStates.Remove(userState);
                    _userStates.Insert(0, userState);
                }

                _ = LoginStore.Local.MarkLoginUsedAsync(userState.User.Id);
            }

            if (userState != null)
            {
                userState.ItemsChanged += UpdateItemListView;
            }

            _itemListView.SetSelectionWithoutNotify(Array.Empty<int>());
            SelectItem(null);

            UpdateUserToolbarMenu();
            UpdateItemListView();

            _loginContainer.style.display =
                _userStates != null && userState == null
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;

            _layoutContainer.style.display =
                userState != null
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;

            if (userState != null)
            {
                _ = userState.GetOrStartItemLoadingTask();
            }
        }

        private void SelectItem(Item? item)
        {
            _selectedItem = item;

            _contentContainer.EnableInClassList("empty", item == null);

            _coverImage.Source = item?.ThumbnailUrl;

            _titleLabel.text = item?.Name ?? "";
            _titleLabel.tooltip = item?.Url.AbsoluteUri ?? "";

            _shopContainer.style.display = string.IsNullOrWhiteSpace(item?.Shop.Name)
                ? DisplayStyle.None
                : DisplayStyle.Flex;

            _shopNameLabel.text = item?.Shop.Name;
            _shopNameLabel.EnableInClassList("link", item?.Shop.Url != null);

            _shopIconImage.Source = item?.Shop.IconUrl;
            _shopIconImage.style.display = item?.Shop.IconUrl == null
                ? DisplayStyle.None
                : DisplayStyle.Flex;

            UpdateBodyScrollView();
        }

        private void SelectContentTab(ContentTab contentTab)
        {
            _selectedContentTab = contentTab;

            _downloadablesTab.SetValueWithoutNotify(
                contentTab == ContentTab.Downloadables);

            _descriptionTab.SetValueWithoutNotify(
                contentTab == ContentTab.Description);

            UpdateBodyScrollView();
        }

        private enum ContentTab
        {
            Downloadables,
            Description,
        }

        private sealed class UserState
        {
            public readonly User User;
            public Item[] Items { get; private set; } = Array.Empty<Item>();
            public CookieContainer CookieContainer { get; }

            public bool IsLoading => _cancellationTokenSource != null;

            public event Action? ItemsChanged;

            private Task? _loadingTask;
            private int _loadingVersion;

            private CancellationTokenSource? _cancellationTokenSource;

            public UserState(User user, CookieContainer cookieContainer)
            {
                User = user;
                CookieContainer = cookieContainer;
            }

            public Task GetOrStartItemLoadingTask()
            {
                if (_loadingTask is { IsCompleted: false } loadingTask)
                {
                    return _cancellationTokenSource?.IsCancellationRequested == true
                        ? RestartAsync(loadingTask, _loadingVersion)
                        : loadingTask;
                }

                _loadingTask = LoadItemsAsync();
                return _loadingTask;

                async Task RestartAsync(Task previousTask, int version)
                {
                    await previousTask;

                    if (version != _loadingVersion)
                    {
                        return;
                    }

                    await GetOrStartItemLoadingTask();
                }
            }

            public async Task ReloadItemsAsync()
            {
                CancelItemLoadingTask();
                var version = _loadingVersion;
                var previousTask = _loadingTask;

                Items = Array.Empty<Item>();
                ItemsChanged?.Invoke();

                if (previousTask != null)
                {
                    await previousTask;
                }

                // A newer reload or account switch supersedes this request.
                if (version != _loadingVersion)
                {
                    return;
                }

                await GetOrStartItemLoadingTask();
            }

            public void CancelItemLoadingTask()
            {
                _loadingVersion++;
                _cancellationTokenSource?.Cancel();
            }

            private async Task LoadItemsAsync()
            {
                using var cancellationTokenSource = new CancellationTokenSource();
                _cancellationTokenSource = cancellationTokenSource;

                var cancellationToken = cancellationTokenSource.Token;
                var items = Array.Empty<Item>();

                try
                {
                    ItemsChanged?.Invoke();

                    using var httpClient = new HttpClient(new HttpClientHandler
                    {
                        CookieContainer = CookieContainer
                    });

                    var client = new BoothClient(httpClient);

                    var itemSources = new Func<
                        int,
                        CancellationToken,
                        Task<(Item[] Items, bool HasNextPage)>>[]
                    {
                        client.GetItemsAsync,
                        client.GetGiftItemsAsync,
                        client.GetFreeItemsAsync
                    };

                    foreach (var itemSource in itemSources)
                    {
                        for (var page = 1;; page++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var result = await itemSource(page, cancellationToken);

                            cancellationToken.ThrowIfCancellationRequested();

                            items = items
                                .Concat(result.Items)
                                .GroupBy(item => item.Id)
                                .Select(group =>
                                {
                                    var item = group.First();

                                    var variation = group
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
                                        item.Shop,
                                        variation);
                                })
                                .ToArray();

                            Items = items;
                            ItemsChanged?.Invoke();

                            if (!result.HasNextPage)
                            {
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    // Cancellation is an expected outcome.
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
                finally
                {
                    _cancellationTokenSource = null;
                    ItemsChanged?.Invoke();
                }
            }
        }
    }
}
