using System.Collections.Generic;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Galaxy
{
    /// <summary>
    /// Holds officers at a location outside the campaign map.
    /// </summary>
    [PersistableObject]
    public sealed class OffMapLocation : ContainerNode
    {
        [PersistableMember(Name = "Officers")]
        private List<Officer> _officers = new();

        /// <summary>
        /// Identifies a faction prison where regular captivity rules apply.
        /// </summary>
        [PersistableAttribute]
        internal bool IsPrison { get; set; }

        /// <summary>
        /// Creates an empty copy for the scene graph to populate.
        /// </summary>
        /// <returns>An empty off-map location.</returns>
        protected override BaseSceneNode CreateNodeCopy() =>
            new OffMapLocation { IsPrison = IsPrison };

        /// <summary>
        /// Checks whether the location can hold this node.
        /// </summary>
        /// <param name="child">The candidate occupant.</param>
        /// <returns>True for officers, restricted in prisons to the holding faction's captives.</returns>
        public override bool CanAcceptChild(ISceneNode child) =>
            child is Officer officer
            && (!IsPrison || officer.IsCaptured && officer.CaptorInstanceID == OwnerInstanceID);

        /// <summary>
        /// Adds an officer to the location.
        /// </summary>
        /// <param name="child">The officer to add.</param>
        public override void AddChild(ISceneNode child)
        {
            if (child is Officer officer)
                _officers.Add(officer);
        }

        /// <summary>
        /// Removes an officer from the location.
        /// </summary>
        /// <param name="child">The officer to remove.</param>
        public override void RemoveChild(ISceneNode child)
        {
            if (child is Officer officer)
                _officers.Remove(officer);
        }

        /// <summary>
        /// Enumerates the officers held at the location.
        /// </summary>
        /// <returns>The location's children.</returns>
        protected override IEnumerable<ISceneNode> EnumerateChildren() => _officers;
    }
}
