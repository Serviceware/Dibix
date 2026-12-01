using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Dibix
{
    internal sealed class MultiMapper : IPostProcessor
    {
        #region Fields
        private readonly HashCollection<CachedEntity> _entityCache = new HashCollection<CachedEntity>();
        private readonly Dictionary<object, HashSet<object>> _collectionMembers = new Dictionary<object, HashSet<object>>(ReferenceComparer.Instance);
        #endregion

        #region Public Methods
        public TReturn MapRow<TReturn>(bool useProjection, params object[] args) where TReturn : new()
        {
            // LEFT JOIN => related entities can be null
            object[] relevantArgs = args.Where(x => x != null).ToArray();

            PropertyMatcher propertyMatcher = new PropertyMatcher();
            for (int i = relevantArgs.Length - 1; i > 0; i--)
            {
                object item = PostProcessor.PostProcess(relevantArgs[i]);
                for (int j = i - 1; j >= 0; j--)
                {
                    object previousItem = GetCachedEntity(relevantArgs, j);
                    EntityDescriptor descriptor = EntityDescriptorCache.GetDescriptor(previousItem.GetType());

                    if (!propertyMatcher.TryMatchProperty(descriptor, item.GetType(), out EntityProperty property))
                        continue;

                    if (!ShouldCollectValue(property, previousItem, item))
                        break;

                    property.SetValue(previousItem, item);
                    break;
                }
            }

            if (!useProjection)
                return (TReturn)args[0];

            return ProjectResult<TReturn>(relevantArgs);
        }
        #endregion

        #region IPostProcessor Members
        public IEnumerable<T> PostProcess<T>(IEnumerable<T> source, Type type)
        {
            // Distinct because the root might be duplicated because of 1->n related rows
            IEnumerable<T> results = source.Distinct(EntityEqualityComparer<T>.Instance);
            return results;
        }
        #endregion

        #region Private Methods
        private object GetCachedEntity(IReadOnlyList<object> items, int index)
        {
            object item = items[index];
            CachedEntity cachedEntity = new CachedEntity(index, item);
            if (!_entityCache.TryGetValue(cachedEntity, out CachedEntity existingCachedEntity))
            {
                existingCachedEntity = cachedEntity;
                _entityCache.Add(cachedEntity);
            }
            return existingCachedEntity.Item;
        }

        private bool ShouldCollectValue(EntityProperty property, object instance, object newValue)
        {
            object currentValue = property.GetValue(instance);
            if (property.IsCollection)
            {
                if (currentValue is not IEnumerable collection)
                    throw new InvalidOperationException($"Collection property '{property.Name}' of type '{instance.GetType()}' is not initialized");

                return CollectMember(collection, newValue);
            }

            EntityDescriptor descriptor = EntityDescriptorCache.GetDescriptor(property.EntityType);
            if (descriptor.IsPrimitive)
                return false; // MultiMap is being used to map a primitive property to a parent entity => Strange

            return currentValue == null;
        }

        // Tracks the members of each collection in a hash set, so a row is checked against the collection by its key's hash instead of by scanning the list.
        // Returns true if the item is not yet part of the collection; the caller then adds it.
        private bool CollectMember(IEnumerable collection, object item)
        {
            if (!_collectionMembers.TryGetValue(collection, out HashSet<object> members))
            {
                members = new HashSet<object>(collection.Cast<object>(), EntityEqualityComparer<object>.Instance);
                _collectionMembers.Add(collection, members);
            }
            return members.Add(item);
        }

        private static TReturn ProjectResult<TReturn>(IEnumerable<object> args) where TReturn : new()
        {
            EntityDescriptor descriptor = EntityDescriptorCache.GetDescriptor(typeof(TReturn));
            TReturn result = new TReturn();
            PropertyMatcher propertyMatcher = new PropertyMatcher();
            foreach (object arg in args.Reverse())
            {
                if (!propertyMatcher.TryMatchProperty(descriptor, arg.GetType(), out EntityProperty property))
                    continue;

                property.SetValue(result, arg);
            }
            return result;
        }
        #endregion

        #region Nested Types
        private readonly struct CachedEntity(int index, object item)
        {
            public int Index { get; } = index;
            public object Item { get; } = item;

            public override bool Equals(object obj) => obj is CachedEntity other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (Index * 397) ^ (Item != null ? EntityEqualityComparer<object>.Instance.GetHashCode(Item) : 0);
                }
            }

            private bool Equals(CachedEntity other) => Index == other.Index && EntityEqualityComparer<object>.Instance.Equals(Item, other.Item);
        }

        // ReferenceEqualityComparer is not available on net48
        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static ReferenceComparer Instance { get; } = new ReferenceComparer();

            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);

            int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
        #endregion
    }
}